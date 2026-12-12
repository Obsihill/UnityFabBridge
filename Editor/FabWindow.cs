using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace UnityFab.Bridge
{
    internal sealed partial class FabWindow : EditorWindow
    {
        private const string PortKey = "UnityFab.Bridge.Port";
        private const string FolderKey = "UnityFab.Bridge.LibraryFolder";
        private const string StylePath = "Packages/com.unityfab.bridge/Editor/FabWindow.uss";
        private const int MaxInbox = 100;
        private const float StackedWidth = 560f;
        private const string AllTypes = "All types";
        private const string AllTags = "All tags";

        [SerializeField] private List<FabAsset> inbox = new List<FabAsset>();
        [SerializeField] private string selectedPath;
        [SerializeField] private string stagingFolder;
        [SerializeField] private bool paused;
        [SerializeField] private int textureSize = FabImportOptions.DefaultTextureSize;
        [SerializeField] private FabSource fabSource;
        private PopupField<FabSource> sourceField;
        private Label levelHint;
        private Action refreshLodFields;
        [SerializeField] private int lodSelection = FabImportOptions.KeepLods;
        [SerializeField] private int firstLod;
        [SerializeField] private int lastLod = FabImportOptions.MaxLodCount - 1;

        private readonly HashSet<string> removedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<FabAsset> visibleAssets = new List<FabAsset>();
        private readonly List<FabAsset> libraryAssets = new List<FabAsset>();
        private readonly FabFolderLibrary folderLibrary = new FabFolderLibrary();
        private readonly FabThumbnails thumbnails = new FabThumbnails();
        private FabReceiver receiver;
        private FabAsset selected;
        private Editor previewEditor;
        private GameObject previewModel;
        private string previewError;
        private double previewRequestedAt;
        private IVisualElementScheduledItem previewWarmup;
        private string pipeline;
        private string search = "";
        private string categoryFilter;
        private string tagFilter;
        private double nextThumbnailUpdate;
        private bool importing;
        private bool showOnline;
        private int port;
        private FabOnlineBrowser online;

        private readonly Dictionary<(Guid, string), string> prefabPaths = new Dictionary<(Guid, string), string>();
        private string failedAsset;
        private string activeAsset;
        private string lastError;
        private FabFeedback feedback;

        internal bool CanImport => !importing && online?.Busy != true;
        internal bool OnlineActive => showOnline;
        internal FabImportOptions ImportOptions => new FabImportOptions(textureSize, lodSelection, firstLod, lastLod,
            showOnline ? fabSource : FabSource.Auto);
        internal FabImportOptions OnlineOptions => ImportOptions.WithSource(fabSource);
        internal void ExpandImportSettings() => optionsFoldout.value = true;

        internal FabAsset GetOnlineAsset(string path, FabOnlineListing listing)
        {
            // Restore a known prefab from the inbox when upgrading a previously imported model.
            var asset = inbox.Find(candidate => string.Equals(candidate.ModelPath, path, StringComparison.OrdinalIgnoreCase))
                ?? FabAsset.FromFile(path);
            asset.OnlineListingId = listing.Id.ToString("N");
            asset.Title = listing.Title;
            asset.Category = listing.Category;
            asset.Tags = listing.Tags.Select(tag => tag.Name).ToList();
            return asset;
        }

        private Label receiverLabel;
        private Label pipelineLabel;
        private Label listHeading;
        private Label folderCaption;
        private Label libraryMessage;
        private Label assetTitle;
        private Label assetDetail;
        private Label assetTags;
        private Button connectButton;
        private Button importButton;
        private Button removeButton;
        private ToolbarButton removeSelection;
        private Button removedButton;
        private PopupField<string> typeFilter;
        private PopupField<string> tagsFilter;
        private FabAssetGrid<FabAsset> grid;
        private VisualElement detail;
        private IMGUIContainer preview;

        [MenuItem("Window/UnityFabBridge")]
        public static void Open()
        {
            var window = GetWindow<FabWindow>();
            window.titleContent = new GUIContent("UnityFabBridge");
            window.Show();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("UnityFabBridge");
            minSize = new Vector2(260, 240);
            port = EditorPrefs.GetInt(PortKey, FabProtocol.DefaultPort);
            folderLibrary.SetFolder(EditorPrefs.GetString(FolderKey, ""));
            LoadPreferences();
            LoadRemovedAssets();
            foreach (FabAsset asset in inbox)
            {
                asset.Category ??= FabCatalog.DefaultCategory;
                asset.Tags ??= new List<string>();
            }
            EditorApplication.update += UpdateInbox;
            AssemblyReloadEvents.beforeAssemblyReload += ReleasePreviewEditor;
        }

        private void OnDisable()
        {
            EditorApplication.update -= UpdateInbox;
            AssemblyReloadEvents.beforeAssemblyReload -= ReleasePreviewEditor;
            receiver?.Dispose();
            receiver = null;
            ReleasePreview();
            online?.Dispose();
            online = null;
            importing = false;
            activeAsset = null;
            receiverLabel = null;
            thumbnails.Dispose();
            folderLibrary.Dispose();
        }

        private VisualElement BuildImportOptions()
        {
            var optionsPanel = new VisualElement();
            optionsPanel.style.flexShrink = 0;
            var bar = new VisualElement().WithClass("fab-import-options");
            optionsPanel.Add(bar);
            sourceField = new PopupField<FabSource>
            {
                name = "fab-download-source",
                choices = new List<FabSource> { FabSource.Auto, FabSource.Tiers, FabSource.Raw, FabSource.High, FabSource.Medium, FabSource.Low },
                formatSelectedValueCallback = source => source == FabSource.Tiers ? "Fab LODs" : "Fab · " + FabImportOptions.SourceLabel(source),
                formatListItemCallback = source => source == FabSource.Tiers ? "Fab LODs (Raw → Low)" : FabImportOptions.SourceLabel(source),
                tooltip = "Choose a Fab archive or build a Unity LODGroup from separate quality tiers. Textures set the import limit."
            };
            sourceField.SetValueWithoutNotify(fabSource);
            bar.Add(sourceField.WithClass("fab-import-option"));
            var texture = new PopupField<int>
            {
                name = "fab-import-texture-size",
                choices = new List<int> { 512, 1024, 2048, 4096, 8192 },
                formatSelectedValueCallback = size => $"Textures · {FabImportOptions.TextureLabel(size)}",
                formatListItemCallback = FabImportOptions.TextureLabel,
                tooltip = "Maximum texture size. Auto requests Low (512/1K), Medium (2K), High (4K) or Raw (8K)."
            };
            texture.value = ImportOptions.TextureSize;
            texture.RegisterValueChangedCallback(evt =>
            {
                textureSize = evt.newValue;
                OptionsChanged();
            });
            bar.Add(texture.WithClass("fab-import-option"));

            var lod = new PopupField<int>
            {
                name = "fab-import-lod",
                choices = new[] { FabImportOptions.KeepLods, FabImportOptions.LodRange, FabImportOptions.HighestDetail }
                    .Concat(Enumerable.Range(0, FabImportOptions.MaxLodCount)).ToList(),
                formatSelectedValueCallback = FabImportOptions.LodLabel,
                formatListItemCallback = FabImportOptions.LodLabel,
                tooltip = "Import all source LODs, a range, or a single level."
            };
            lod.value = ImportOptions.Lod;
            bar.Add(lod.WithClass("fab-import-option"));

            var range = new VisualElement().WithClass("fab-import-options");
            optionsPanel.Add(range);
            var start = new PopupField<int> { name = "fab-import-lod-start", formatSelectedValueCallback = value => $"From LOD{value}",
                formatListItemCallback = value => $"LOD{value}" };
            var end = new PopupField<int> { name = "fab-import-lod-end", formatSelectedValueCallback = value => $"To LOD{value}",
                formatListItemCallback = value => $"LOD{value}" };
            range.Add(start.WithClass("fab-import-option"));
            range.Add(end.WithClass("fab-import-option"));
            levelHint = new Label(FabTiers.Mapping).WithClass("fab-level-hint");
            optionsPanel.Add(levelHint);

            void RefreshRange()
            {
                bool tiers = showOnline && fabSource == FabSource.Tiers;
                sourceField.style.display = showOnline ? DisplayStyle.Flex : DisplayStyle.None;
                int limit = tiers ? FabTiers.Sources.Length : FabImportOptions.MaxLodCount;
                if (lodSelection >= limit)
                    lodSelection = FabImportOptions.KeepLods;
                firstLod = Math.Min(firstLod, limit - 1);
                lastLod = Math.Min(lastLod, limit - 1);
                FabImportOptions current = ImportOptions;
                lod.choices = new[] { FabImportOptions.KeepLods, FabImportOptions.LodRange, FabImportOptions.HighestDetail }
                    .Concat(Enumerable.Range(0, limit)).ToList();
                lod.formatSelectedValueCallback = value => tiers && value == FabImportOptions.KeepLods ? "All Fab levels" :
                    tiers && value >= 0 && value < limit ? $"LOD{value} · {FabTiers.Sources[value]}" : FabImportOptions.LodLabel(value);
                lod.formatListItemCallback = lod.formatSelectedValueCallback;
                lod.SetValueWithoutNotify(current.Lod);
                start.choices = Enumerable.Range(0, current.LastLod + 1).ToList();
                end.choices = Enumerable.Range(current.FirstLod, limit - current.FirstLod).ToList();
                start.SetValueWithoutNotify(current.FirstLod);
                end.SetValueWithoutNotify(current.LastLod);
                range.style.display = current.UsesRange ? DisplayStyle.Flex : DisplayStyle.None;
                levelHint.style.display = tiers || showOnline && current.AutoLevels ? StyleKeyword.Null : DisplayStyle.None;
                levelHint.text = tiers ? FabTiers.Mapping : "Single FBX → " + FabTiers.Mapping;
            }

            refreshLodFields = RefreshRange;
            sourceField.RegisterValueChangedCallback(evt =>
            {
                fabSource = evt.newValue;
                RefreshRange();
                OptionsChanged();
            });
            lod.RegisterValueChangedCallback(evt =>
            {
                lodSelection = evt.newValue;
                RefreshRange();
                OptionsChanged();
            });
            start.RegisterValueChangedCallback(evt =>
            {
                firstLod = evt.newValue;
                RefreshRange();
                OptionsChanged();
            });
            end.RegisterValueChangedCallback(evt =>
            {
                lastLod = evt.newValue;
                RefreshRange();
                OptionsChanged();
            });
            RefreshRange();
            return optionsPanel;
        }

        private void BuildLibrary(VisualElement header, VisualElement pane)
        {
            var toolbar = new Toolbar();
            localSearch = new ToolbarSearchField { value = search, name = "fab-keywords",
                tooltip = "Search names, filenames, types and tags" }.WithClass("fab-search");
            var searchText = localSearch.Q<TextField>();
            if (searchText != null)
                SetSearchHint(searchText, "Search library");
            localSearch.RegisterValueChangedCallback(change =>
            {
                search = change.newValue;
                RefreshList();
            });
            toolbar.Add(localSearch);
            toolbar.Add(new ToolbarButton(() => Application.OpenURL(FabCatalog.FabSearchUrl(search)))
                { text = "Search Fab", name = "fab-search-online", tooltip = "Search on fab.com" });
            var folderButton = new ToolbarButton { text = "Folder…", tooltip = "Register an extracted Fab download folder" };
            folderButton.clicked += () =>
            {
                if (string.IsNullOrEmpty(folderLibrary.Folder))
                {
                    ChooseFolder();
                    return;
                }
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("Change folder…"), false, ChooseFolder);
                menu.AddItem(new GUIContent("Scan now"), false, folderLibrary.RequestScan);
                menu.AddItem(new GUIContent("Unregister folder"), false, () => SetLibraryFolder(""));
                menu.DropDown(folderButton.worldBound);
            };
            toolbar.Add(folderButton);
            header.Add(toolbar);
            var filters = new VisualElement().WithClass("fab-row");
            typeFilter = new PopupField<string>(new List<string> { AllTypes }, 0) { name = "fab-type-filter", tooltip = "Asset type" };
            typeFilter.RegisterValueChangedCallback(change =>
            {
                categoryFilter = change.newValue == AllTypes ? null : change.newValue;
                RefreshList();
            });
            tagsFilter = new PopupField<string>(new List<string> { AllTags }, 0) { name = "fab-tag-filter", tooltip = "Asset tag" };
            tagsFilter.RegisterValueChangedCallback(change =>
            {
                tagFilter = change.newValue == AllTags ? null : change.newValue;
                RefreshList();
            });
            filters.Add(typeFilter.WithClass("fab-fill"));
            filters.Add(tagsFilter.WithClass("fab-fill"));
            removedButton = new Button(ShowRemovedAssets) { name = "fab-library-restore", tooltip = "Restore a removed asset" };
            filters.Add(removedButton);
            header.Add(filters);
            folderCaption = new Label().WithClass("fab-folder");
            header.Add(folderCaption);

            libraryMessage = new Label().WithClass("fab-library-message");
            pane.Add(libraryMessage);
            grid = new FabAssetGrid<FabAsset>(thumbnailSize, LocalTitle, asset => asset.Category,
                thumbnails.Get, LocalBadge, ShowAsset, ShowAsset, _ => pipeline != null && CanImport,
                asset => FabDrop.Start(this, asset), LocalMenu, multiSelect: true);
            pane.Add(grid.View);
        }

        private void ChooseFolder()
        {
            string folder = EditorUtility.OpenFolderPanel("Register a Fab download folder", folderLibrary.Folder, "");
            if (!string.IsNullOrEmpty(folder))
                SetLibraryFolder(folder);
        }

        private void SetLibraryFolder(string folder, bool remember = true)
        {
            folderLibrary.SetFolder(folder);
            if (remember)
                EditorPrefs.SetString(FolderKey, folder);
            RefreshLibrarySelection();
        }

        private void ToggleReceiver()
        {
            if (receiver == null)
            {
                paused = false;
                StartReceiver();
                return;
            }
            paused = true;
            receiver.Dispose();
            receiver = null;
            RefreshConnection();
        }

        private void StartReceiver()
        {
            receiver?.Dispose();
            receiver = null;
            try
            {
                receiver = new FabReceiver(port, Application.unityVersion, pipeline ?? "Unity");
                receiverError = null;
            }
            catch (SocketException exception)
            {
                receiverError = $"Port {port} is unavailable. {exception.Message}";
            }
            RefreshConnection();
        }

        private void RefreshConnection()
        {
            receiverLabel.text = receiver != null ? "Listening" : receiverError == null ? "Not listening" : "Port busy";
            receiverLabel.tooltip = receiverError ?? $"Launcher · localhost · {port}";
            settings.tooltip = receiverError ?? $"Launcher · {receiverLabel.text} · {port}";
            connectButton.text = receiver != null ? "Pause" : "Listen";
        }

        internal void RefreshPipeline()
        {
            pipelineLabel.text = pipeline == null ? "No SRP" : $"{pipeline} Lit";
            pipelineLabel.tooltip = pipeline == null ? "Activate URP or HDRP to import prefabs." : pipelineLabel.text;
            bool multiple = grid.Selection.Count > 1;
            importButton.SetEnabled(!multiple && selected != null && pipeline != null && CanImport);
            removeButton.SetEnabled(selected != null && CanImport);
            removeButton.text = multiple ? $"Remove Selected ({grid.Selection.Count})" : "Remove from Library";
            removeSelection.style.display = !showOnline && multiple ? DisplayStyle.Flex : DisplayStyle.None;
            removeSelection.text = $"Remove ({grid.Selection.Count})";
            removeSelection.SetEnabled(CanImport);
            online?.UpdateActions();
        }

        private void UpdateInbox()
        {
            if (receiverLabel == null)
                return;
            string current = FabImporter.Pipeline;
            if (current != pipeline)
            {
                pipeline = current;
                thumbnails.Dispose();
                ReleasePreview();
                if (!showOnline)
                    ShowAsset(selected);
                RefreshPipeline();
                RefreshBadges();
            }
            if (folderLibrary.Poll(EditorApplication.timeSinceStartup))
                RefreshLibrarySelection();
            if (!importing && !EditorApplication.isCompiling && !EditorApplication.isUpdating &&
                EditorApplication.timeSinceStartup >= nextThumbnailUpdate)
            {
                nextThumbnailUpdate = EditorApplication.timeSinceStartup + 0.12;
                if (showOnline)
                    online.LoadVisibleThumbnails();
                else
                {
                    thumbnails.Update(grid.VisibleItems.ToList(), pipeline, selected, previewModel, EditorApplication.timeSinceStartup);
                    grid.RefreshImages();
                }
            }
            if (receiver == null)
                return;

            FabAsset first = null;
            while (receiver.Assets.TryDequeue(out FabAsset asset))
            {
                AddAsset(asset);
                first ??= asset;
            }
            if (first != null)
            {
                RefreshList();
                if (!showOnline && !removedAssets.Contains(first.ModelPath))
                    ShowAsset(first);
            }
            while (receiver.Errors.TryDequeue(out string message))
                if (CanImport)
                    SetStatus(message, HelpBoxMessageType.Warning);
        }

        private void OpenFbx()
        {
            string path = EditorUtility.OpenFilePanel("Open an exported Fab FBX", "", "fbx");
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                FabAsset item = FabAsset.FromFile(path);
                AddAsset(item);
                RestoreAsset(item.ModelPath);
                RefreshList();
                SwitchTab(false);
                ShowAsset(item);
            }
            catch (Exception exception) { SetStatus(exception.Message, HelpBoxMessageType.Error); }
        }

        internal void RememberDownload(FabAsset asset)
        {
            AddAsset(asset);
            RefreshList();
        }

        private void AddAsset(FabAsset asset)
        {
            var existing = inbox.Find(candidate => string.Equals(candidate.ModelPath, asset.ModelPath, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
                inbox.Remove(existing);
            inbox.Insert(0, asset);
            if (inbox.Count > MaxInbox)
                inbox.RemoveAt(inbox.Count - 1);
        }

        private void RefreshLibrarySelection()
        {
            string activePath = selectedPath;
            RefreshList();
            if (!string.IsNullOrEmpty(activePath))
            {
                var updated = libraryAssets.Find(asset => string.Equals(asset.ModelPath, activePath, StringComparison.OrdinalIgnoreCase));
                ShowAsset(updated);
            }
        }

        private static string RemovedAssetsKey => $"UnityFab.Bridge.Removed.{Hash128.Compute(Application.dataPath)}";

        private void LoadRemovedAssets()
        {
            removedAssets.Clear();
            try
            {
                var paths = JsonConvert.DeserializeObject<string[]>(EditorPrefs.GetString(RemovedAssetsKey, "[]"));
                if (paths != null)
                    removedAssets.UnionWith(paths.Where(path => !string.IsNullOrEmpty(path)));
            }
            catch (JsonException exception) { Debug.LogWarning($"UnityFabBridge could not read removed library assets. {exception.Message}"); }
        }

        private void SaveRemovedAssets() => EditorPrefs.SetString(RemovedAssetsKey, JsonConvert.SerializeObject(removedAssets));

        private void RemoveSelectedFromLibrary()
        {
            RemoveFromLibrary(grid.Selection);
        }

        private void RemoveFromLibrary(IEnumerable<FabAsset> assets)
        {
            if (!CanImport)
                return;
            var visible = new HashSet<FabAsset>(visibleAssets);
            var paths = assets.Where(visible.Contains).Select(a => a.ModelPath)
                .Where(removedAssets.Add).ToArray();
            if (paths.Length == 0)
                return;
            string title = paths.Length == 1 ? visibleAssets.First(a => a.ModelPath == paths[0]).Title
                : AssetCount(paths.Length);
            SaveRemovedAssets();
            ShowAsset(null);
            RefreshList();
            feedback.Show($"Removed {title}", button: "Undo", onClick: () => RestoreAssets(paths));
        }

        private void ShowRemovedAssets()
        {
            var menu = new GenericMenu();
            foreach (string path in removedAssets.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                string folder = Path.GetDirectoryName(path)?.Replace('\\', '›').Replace('/', '›');
                menu.AddItem(new GUIContent($"{Path.GetFileName(path)}  ·  {folder}"), false, () => RestoreAsset(path));
            }
            menu.DropDown(removedButton.worldBound);
        }

        private void RestoreAsset(string path) => RestoreAssets(new[] { path });

        private void RestoreAssets(IEnumerable<string> paths)
        {
            int before = removedAssets.Count;
            removedAssets.ExceptWith(paths);
            if (removedAssets.Count == before)
                return;
            SaveRemovedAssets();
            RefreshList();
            if (CanImport)
                SetStatus("");
        }

        private void RefreshList()
        {
            libraryAssets.Clear();
            libraryAssets.AddRange(inbox.Where(asset => !removedAssets.Contains(asset.ModelPath)));
            var byPath = new Dictionary<string, FabAsset>(StringComparer.OrdinalIgnoreCase);
            foreach (FabAsset asset in inbox)
                byPath[asset.ModelPath] = asset;
            foreach (FabAsset asset in folderLibrary.Assets.OrderBy(asset => asset.Title, StringComparer.OrdinalIgnoreCase))
            {
                if (removedAssets.Contains(asset.ModelPath))
                    continue;
                if (byPath.TryGetValue(asset.ModelPath, out FabAsset received))
                {
                    if (received.Category == FabCatalog.DefaultCategory)
                        received.Category = asset.Category;
                    foreach (string tag in asset.Tags)
                    {
                        if (!received.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                            received.Tags.Add(tag);
                    }
                }
                else
                    libraryAssets.Add(asset);
            }

            categoryFilter = SetFilterChoices(typeFilter, AllTypes, categoryFilter, libraryAssets.Select(asset => asset.Category));
            tagFilter = SetFilterChoices(tagsFilter, AllTags, tagFilter, libraryAssets.SelectMany(asset => asset.Tags));
            string[] words = search.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            visibleAssets.Clear();
            visibleAssets.AddRange(libraryAssets.Where(asset => FabCatalog.Matches(asset, words, categoryFilter, tagFilter)));
            listHeading.text = visibleAssets.Count == libraryAssets.Count
                ? AssetCount(libraryAssets.Count) : $"{visibleAssets.Count} of {libraryAssets.Count}";
            removedButton.text = $"Removed ({removedAssets.Count})";
            removedButton.style.display = removedAssets.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            string folder = folderLibrary.Folder;
            string folderName = string.IsNullOrEmpty(folder) ? null : Path.GetFileName(folder.TrimEnd('/', '\\'));
            folderCaption.text = string.IsNullOrEmpty(folder) ? "No download folder registered" :
                string.IsNullOrEmpty(folderName) ? folder : folderName;
            folderCaption.tooltip = folder;
            folderCaption.style.display = string.IsNullOrEmpty(folder) || rootVisualElement.ClassListContains("fab-narrow")
                ? DisplayStyle.None : DisplayStyle.Flex;
            bool noAssets = visibleAssets.Count == 0;
            libraryMessage.text = folderLibrary.Warning ?? (libraryAssets.Count > 0
                ? "No assets match these filters."
                : "Unzip Fab downloads in the registered folder to list their FBX files.");
            libraryMessage.style.display = noAssets || folderLibrary.Warning != null ? DisplayStyle.Flex : DisplayStyle.None;
            grid.View.style.display = noAssets ? DisplayStyle.None : DisplayStyle.Flex;
            bool wasMultiple = grid.Selection.Count > 1;
            grid.SetItems(visibleAssets);
            if (selected != null && !visibleAssets.Contains(selected))
                ShowAsset(null);
            else if (wasMultiple && selected != null)
                ShowAsset(selected);
            else
            {
                grid.SetSelection(selected);
                RefreshPipeline();
            }
        }

        private static string SetFilterChoices(PopupField<string> filter, string all, string selectedValue, IEnumerable<string> values)
        {
            var choices = values.Where(value => !string.IsNullOrWhiteSpace(value) && value != all)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Prepend(all).ToList();
            if (!filter.choices.SequenceEqual(choices))
                filter.choices = choices;
            string selected = choices.FirstOrDefault(value => string.Equals(value, selectedValue, StringComparison.OrdinalIgnoreCase));
            filter.SetValueWithoutNotify(selected ?? all);
            filter.tooltip = filter.value;
            return selected;
        }

        private void ShowAsset(FabAsset asset)
        {
            bool changed = !ReferenceEquals(asset, selected) || (asset != null && !previewModel);
            selected = asset;
            selectedPath = asset?.ModelPath;
            grid.SetSelection(selected);
            RefreshPipeline();
            if (asset != null && !showOnline)
                RevealDetail();
            else if (online != null)
                UpdateDetail();
            if (asset == null || showOnline)
            {
                ReleasePreview();
                return;
            }
            if (grid.Selection.Count > 1)
            {
                ReleasePreview();
                assetTitle.text = $"{grid.Selection.Count} assets selected";
                assetTitle.tooltip = assetTitle.text;
                assetDetail.text = "Source files and prefabs will be kept.";
                assetDetail.tooltip = assetDetail.text;
                assetTags.style.display = DisplayStyle.None;
                previewError = "Shift · range     Ctrl / Cmd · toggle";
                preview.MarkDirtyRepaint();
                return;
            }

            assetTitle.text = LocalTitle(asset);
            assetTitle.tooltip = assetTitle.text;
            if (changed)
            {
                ReleasePreview();
                try
                {
                    asset.EnsureMaterials();
                    string path = PrefabPath(asset);
                    if (!string.IsNullOrEmpty(path))
                        previewModel = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (!previewModel)
                    {
                        stagingFolder = FabImporter.MakeUniqueFolder("Assets", "__UnityFabPreview");
                        previewModel = FabImporter.CopyModel(asset.ModelPath, stagingFolder);
                    }
                    previewEditor = Editor.CreateEditor(previewModel);
                    previewRequestedAt = EditorApplication.timeSinceStartup;
                    // The first repaint can occur before the preview layout or render pipeline is ready.
                    previewWarmup = preview.schedule.Execute(() =>
                    {
                        preview.MarkDirtyRepaint();
                        Repaint();
                    }).Every(100).ForDuration(600);
                }
                catch (Exception exception)
                {
                    ReleasePreview();
                    previewError = exception.Message;
                }
            }
            int textureCount = asset.Materials?.SelectMany(material => material.Maps).Select(map => map.Path).Distinct().Count() ?? 0;
            string lodInfo = FabLods.Describe(asset, string.IsNullOrEmpty(stagingFolder) ? null : previewModel);
            assetDetail.text = $"{asset.Category}  ·  {textureCount} textures{lodInfo}";
            assetDetail.tooltip = asset.ModelPath;
            assetTags.text = string.Join("  ·  ", asset.Tags);
            assetTags.tooltip = assetTags.text;
            assetTags.style.display = asset.Tags.Count > 0 ? StyleKeyword.Null : DisplayStyle.None;
            preview.MarkDirtyRepaint();
        }

        private void ReleasePreview()
        {
            previewWarmup?.Pause();
            previewWarmup = null;
            ReleasePreviewEditor();
            previewModel = null;
            previewError = null;
            if (!string.IsNullOrEmpty(stagingFolder))
                AssetDatabase.DeleteAsset(stagingFolder);
            stagingFolder = null;
        }

        private void ReleasePreviewEditor()
        {
            if (previewEditor)
                DestroyImmediate(previewEditor);
            previewEditor = null;
        }

        private void DrawPreview()
        {
            Rect rect = preview.contentRect;
            if (rect.width < 2 || rect.height < 2)
                return;
            if (pipeline != FabImporter.Pipeline)
            {
                GUI.Label(rect, "Updating model preview…", EditorStyles.centeredGreyMiniLabel);
                return;
            }
            if (previewEditor && previewEditor.HasPreviewGUI())
            {
                previewEditor.OnInteractivePreviewGUI(rect, EditorStyles.helpBox);
                return;
            }
            bool waiting = previewModel && EditorApplication.timeSinceStartup - previewRequestedAt < 3;
            var texture = previewModel ? AssetPreview.GetAssetPreview(previewModel) : null;
            if (texture)
                GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);
            else
                GUI.Label(rect, previewError ?? (waiting ? "Preparing model preview…" : "Model preview unavailable"),
                    EditorStyles.centeredGreyMiniLabel);
            if (waiting && !texture)
                preview.MarkDirtyRepaint();
        }

        private void OnProjectChange()
        {
            if (online != null && !importing)
                RefreshBadges();
        }

        private void RefreshBadges()
        {
            prefabPaths.Clear();
            grid?.RefreshBadges();
            online?.Grid.RefreshBadges();
        }

        internal string PrefabPath(Guid id) => PrefabPath(id, OnlineOptions);

        private string PrefabPath(Guid id, FabImportOptions options)
        {
            if (pipeline == null)
                return null;
            if (!prefabPaths.TryGetValue((id, options.Key), out string path))
            {
                path = FabImportedPrefabs.Lookup(id, pipeline, options);
                if (options.AutoLevels)
                    path = FabImportedPrefabs.Lookup(id, pipeline, options.WithSource(FabSource.Tiers)) ?? path;
                prefabPaths[(id, options.Key)] = path;
            }
            return path;
        }

        private static FabImportOptions LocalOptions(FabAsset asset, FabImportOptions options)
        {
            if (string.IsNullOrEmpty(asset.OnlineListingId))
                return options;
            var quality = FabTiers.Downloaded(asset);
            if (quality == FabOnlineClient.QualityForTextureSize(options.TextureSize) &&
                asset.ImportedOptionsKey != options.WithSource(quality).Key)
                return options;
            return options.WithSource(quality);
        }

        private string PrefabPath(FabAsset asset)
        {
            var options = LocalOptions(asset, ImportOptions.WithSource(FabSource.Auto));
            if (asset.ImportedPipeline == pipeline && asset.ImportedOptionsKey == options.Key &&
                !string.IsNullOrEmpty(asset.PrefabPath) && AssetDatabase.LoadAssetAtPath<GameObject>(asset.PrefabPath))
                return asset.PrefabPath;
            return Guid.TryParse(asset.OnlineListingId, out var id) ? PrefabPath(id, options) : null;
        }

        private static string Identity(FabAsset asset) => string.IsNullOrEmpty(asset.OnlineListingId)
            ? asset.ModelPath : asset.OnlineListingId;

        internal static string AssetCount(int count) => count == 1 ? "1 asset" : $"{count} assets";

        internal static string LocalTitle(FabAsset asset)
        {
            if (string.IsNullOrEmpty(asset.OnlineListingId))
                return asset.Title;
            // Use the FBX's actual tier, since Fab may have substituted a different download quality.
            string quality = FabOnlineClient.SourceQuality(asset.ModelPath);
            if (quality.Length == 0 && asset.DownloadSource != FabSource.Auto)
                quality = asset.DownloadSource.ToString();
            return quality.Length == 0 ? asset.Title : $"{asset.Title} ({quality})";
        }

        private (string, string) LocalBadge(FabAsset asset)
        {
            string prefab = PrefabPath(asset);
            return Badge(Identity(asset), prefab, !string.IsNullOrEmpty(asset.OnlineListingId), true);
        }

        internal (string, string) Badge(string key, string prefab, bool cached, bool free)
        {
            if (key == activeAsset)
                return ("WaitSpin00", "Working…");
            if (key == failedAsset)
                return ("console.warnicon.sml", lastError);
            if (!free)
                return ("LockIcon-On", "View license on Fab");
            if (prefab != null)
                return ("TestPassed", "Imported with these settings · " + prefab);
            if (cached)
                return ("Import", "Downloaded · Drag to Project or Scene");
            return (null, "Drag to Project or Scene");
        }

        internal static void AddAction(GenericMenu menu, string label, bool available, GenericMenu.MenuFunction action)
        {
            if (available)
                menu.AddItem(new GUIContent(label), false, action);
            else
                menu.AddDisabledItem(new GUIContent(label));
        }

        internal static void AddLocations(GenericMenu menu, string prefab, string file, string page)
        {
            menu.AddSeparator("");
            AddAction(menu, "Show in Project", prefab != null, () => RevealPrefab(prefab));
            AddAction(menu, "Show in Explorer", File.Exists(file), () => EditorUtility.RevealInFinder(file));
            AddAction(menu, "View on Fab", page != null, () => Application.OpenURL(page));
        }

        private void LocalMenu(FabAsset asset)
        {
            var menu = new GenericMenu();
            AddAction(menu, "Preview", true, () => ShowAsset(asset));
            AddAction(menu, "Import Prefab", CanImport && pipeline != null,
                () => ScheduleImport(asset, new FabDrop.Target(), ImportOptions));
            string page = Guid.TryParse(asset.OnlineListingId, out var id) ? $"https://www.fab.com/listings/{id}" : null;
            AddLocations(menu, PrefabPath(asset), asset.ModelPath, page);
            menu.AddSeparator("");
            var targets = grid.IsSelected(asset) ? grid.Selection.ToArray() : new[] { asset };
            string label = targets.Length > 1 ? $"Remove Selected ({targets.Length})" : "Remove from Library";
            AddAction(menu, label, CanImport, () => RemoveFromLibrary(targets));
            menu.ShowAsContext();
        }

        private static void RevealPrefab(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab)
                FabDrop.Target.Reveal(prefab);
        }

        internal void StartTask(string key)
        {
            activeAsset = key;
            failedAsset = null;
            RefreshBadges();
            RefreshPipeline();
        }

        internal void DownloadStatus(string phase, string name, float fraction, Action cancel) =>
            feedback.Show($"{phase} {name}…", button: "Cancel", onClick: cancel, working: true, fraction: fraction);

        internal void FailTask(string key, string message, Action retry, bool canceled = false)
        {
            failedAsset = key;
            lastError = message;
            feedback.Show(message, canceled ? HelpBoxMessageType.Info : HelpBoxMessageType.Error, "Retry", retry);
        }

        internal void EndTask()
        {
            activeAsset = null;
            RefreshPipeline();
            RefreshBadges();
        }

        internal void ScheduleImport(FabAsset asset, FabDrop.Target target, FabImportOptions options,
            Action<FabImportOptions> retryOnline = null)
        {
            if (asset == null || !CanImport)
                return;

            importing = true;
            StartTask(Identity(asset));
            feedback.Show($"Importing {asset.Title}…", working: true);
            var current = feedback;
            EditorApplication.delayCall += () =>
            {
                if (!this || current != feedback || online == null)
                    return;
                bool progressShown = false;
                double started = EditorApplication.timeSinceStartup;
                void Report(string phase, float fraction)
                {
                    feedback.Show($"{phase} · {asset.Title}", working: true, fraction: fraction);
                    Repaint();
                    // Synchronous AssetDatabase calls can block normal panel repaints on large models.
                    if (EditorApplication.timeSinceStartup - started > 0.35 && !Application.isBatchMode)
                    {
                        EditorUtility.DisplayProgressBar("UnityFabBridge", $"{phase} · {asset.Title}", fraction);
                        progressShown = true;
                    }
                }
                try
                {
                    target.Validate();
                    FabAsset source = asset;
                    if (retryOnline == null && options.AutoLevels && !string.IsNullOrEmpty(asset.OnlineListingId) &&
                        !FabTiers.HasNativeLevels(asset))
                        source = FabTiers.CachedLevels(asset, libraryAssets, options);
                    var effective = source.TierSources != null ? options.WithSource(FabSource.Tiers)
                        : retryOnline == null ? LocalOptions(source, options) : options;
                    GameObject prefab = FabImporter.ImportWithProgress(source, target.Folder, target.Pipeline, effective,
                        out int unmatched, out bool reused, Report);
                    target.Complete(prefab);
                    if (ReferenceEquals(asset, selected))
                    {
                        ReleasePreview();
                        ShowAsset(asset);
                    }
                    if (asset.TierSources == null && !inbox.Contains(asset))
                        AddAsset(asset);
                    thumbnails.Invalidate(asset);
                    RefreshList();
                    string result = reused ? $"Reused existing prefab · {prefab.name}" : $"Imported {prefab.name}";
                    if (unmatched > 0)
                        result += $" · {unmatched} material slot(s) had no matching texture set.";
                    string path = AssetDatabase.GetAssetPath(prefab);
                    feedback.Show(result, unmatched == 0 ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning,
                        "Show in Project", () => RevealPrefab(path));
                }
                catch (Exception exception)
                {
                    bool adjustLod = exception is FabLods.UnavailableException;
                    if (adjustLod)
                        optionsFoldout.value = true;
                    FailTask(Identity(asset), exception.Message, () =>
                    {
                        // Recover from missing source levels without making the user repeat the drag.
                        var next = adjustLod ? (retryOnline == null ? ImportOptions.WithSource(FabSource.Auto) : OnlineOptions) : options;
                        if (retryOnline != null)
                            retryOnline(next);
                        else
                            ScheduleImport(asset, target, next);
                    });
                }
                finally
                {
                    if (progressShown)
                        EditorUtility.ClearProgressBar();
                    importing = false;
                    EndTask();
                }
            };
        }

        internal void SetStatus(string value, HelpBoxMessageType type = HelpBoxMessageType.Info) => feedback.Show(value, type);
    }

    internal static class FabVisualElement
    {
        public static T WithClass<T>(this T element, string className) where T : VisualElement
        {
            element.AddToClassList(className);
            return element;
        }
    }
}
