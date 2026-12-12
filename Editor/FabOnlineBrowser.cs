using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace UnityFab.Bridge
{
    internal sealed class FabOnlineBrowser : IDisposable
    {
        public VisualElement Header { get; } = new VisualElement().WithClass("fab-controls");
        public VisualElement View { get; } = new VisualElement().WithClass("fab-catalog");
        public VisualElement Detail { get; } = new VisualElement().WithClass("fab-detail");
        public VisualElement Paging { get; } = new VisualElement().WithClass("fab-paging");
        public ToolbarSearchField SearchField { get; }
        public FabAssetGrid<FabOnlineListing> Grid { get; }
        public bool Busy => transfer != null;
        public bool HasSelection => listing != null;

        private readonly FabWindow window;
        private readonly string cacheRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/UnityFabBridge/Quixel"));
        private readonly string eulaKey = "UnityFab.Bridge.FabEula." + Hash128.Compute(Application.dataPath);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly SemaphoreSlim imageSlots = new SemaphoreSlim(4);
        private readonly Dictionary<Guid, Texture2D> thumbnails = new Dictionary<Guid, Texture2D>();
        private readonly HashSet<Guid> pendingImages = new HashSet<Guid>();
        private readonly Dictionary<(Guid, FabSource), string> cachePaths = new Dictionary<(Guid, FabSource), string>();
        private readonly Dictionary<(Guid, string), FabAsset> loadedModels = new Dictionary<(Guid, string), FabAsset>();
        private readonly Dictionary<string, string> browseTags = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["rock"] = "Rock", ["wood"] = "Wood", ["forest"] = "Forest", ["ground"] = "Ground", ["metal"] = "Metal"
        };
        private readonly Dictionary<string, Button> tagButtons = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Button moreTags;
        private readonly Label resultsStatus;
        private readonly Label count;
        private readonly Button previousPage;
        private readonly Button nextPage;
        private readonly Label title;
        private readonly Label summary;
        private readonly Label tags;
        private readonly Button previewButton;
        private readonly Button importButton;
        private readonly Image photo;
        private readonly IMGUIContainer modelPreview;

        private CancellationTokenSource searchRequest;
        private CancellationTokenSource detailRequest;
        private CancellationTokenSource transfer;
        private CancellationTokenSource imageRequest;
        private IVisualElementScheduledItem debounce;
        private IVisualElementScheduledItem previewWarmup;
        private string seller;
        private string selectedTag = "";
        private string next;
        private string previous;
        private string cursor;
        private string stagingFolder;
        private Texture2D detailImage;
        private Editor modelEditor;
        private FabOnlineListing listing;
        private JObject details;
        private bool started;
        private bool disposed;

        public FabOnlineBrowser(FabWindow window, int size)
        {
            this.window = window;
            var toolbar = new Toolbar();
            SearchField = new ToolbarSearchField { name = "fab-online-keywords", tooltip = "Find Quixel FBX models on Fab" }
                .WithClass("fab-search");
            var text = SearchField.Q<TextField>();
            if (text != null)
            {
                text.maxLength = 500;
                text.textEdition.placeholder = "Search Quixel models";
            }
            SearchField.RegisterValueChangedCallback(_ =>
            {
                searchRequest?.Cancel();
                previousPage.SetEnabled(false);
                nextPage.SetEnabled(false);
                debounce?.Pause();
                debounce = SearchField.schedule.Execute(() => Search(null)).StartingIn(450);
            });
            SearchField.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                    Search(null);
            });
            toolbar.Add(SearchField);
            toolbar.Add(new ToolbarButton(() => Search(cursor)) { text = "Refresh", tooltip = "Reload this page" });
            Header.Add(toolbar);

            var tagBar = new VisualElement().WithClass("fab-tag-bar");
            tagBar.Add(CreateTagButton("", "All"));
            foreach (var tag in browseTags)
                tagBar.Add(CreateTagButton(tag.Key, tag.Value));
            moreTags = new Button(OpenTagMenu) { name = "fab-online-more-tags", tooltip = "Browse tags from Fab results" }
                .WithClass("fab-more");
            tagBar.Add(moreTags);
            Header.Add(tagBar);
            Header.RegisterCallback<GeometryChangedEvent>(evt => FitTags(evt.newRect.width));
            UpdateTagButtons();

            resultsStatus = new Label().WithClass("fab-library-message");
            View.Add(resultsStatus);
            Grid = new FabAssetGrid<FabOnlineListing>(size, item => item.Title, item => item.Category, Thumbnail, Badge,
                Select, Preview, CanDrop, StartDrag, ShowMenu);
            View.Add(Grid.View);

            previousPage = new ToolbarButton(() => Search(previous)) { text = "‹", tooltip = "Previous page" };
            nextPage = new ToolbarButton(() => Search(next)) { text = "›", tooltip = "Next page" };
            previousPage.SetEnabled(false);
            nextPage.SetEnabled(false);
            count = new Label().WithClass("fab-count");
            Paging.Add(previousPage);
            Paging.Add(count);
            Paging.Add(nextPage);

            var heading = new VisualElement().WithClass("fab-row");
            title = new Label().WithClass("fab-asset-title");
            summary = new Label().WithClass("fab-detail-copy");
            tags = new Label().WithClass("fab-asset-tags");
            heading.Add(title);
            heading.Add(new Button(() => { if (listing != null) Application.OpenURL(listing.Page); })
                { text = "Fab ↗", tooltip = "View on Fab" });
            heading.Add(FabWindow.CloseButton(ResetSelection));
            Detail.Add(heading);
            Detail.Add(summary);
            Detail.Add(tags);
            photo = new Image { scaleMode = ScaleMode.ScaleToFit, tooltip = "Drag the image to Project or Scene" }
                .WithClass("fab-preview");
            photo.AddManipulator(new FabThumbnailDrag(() => CanDrop(listing), () => StartDrag(listing)));
            Detail.Add(photo);
            modelPreview = new IMGUIContainer(() =>
            {
                Rect rect = modelPreview.contentRect;
                if (modelEditor && modelEditor.HasPreviewGUI() && rect.width > 2 && rect.height > 2)
                    modelEditor.OnInteractivePreviewGUI(rect, EditorStyles.helpBox);
            }).WithClass("fab-preview");
            modelPreview.style.display = DisplayStyle.None;
            Detail.Add(modelPreview);
            var actions = new VisualElement().WithClass("fab-actions");
            previewButton = new Button(() =>
            {
                if (modelEditor)
                {
                    ReleaseModel();
                    OptionsChanged();
                }
                else
                    Preview(listing);
            }) { text = "Preview FBX", name = "fab-online-preview" };
            importButton = new Button(() => Drop(listing, new FabDrop.Target(), window.ImportOptions))
                { text = "Import Prefab", name = "fab-online-import" };
            actions.Add(previewButton.WithClass("fab-fill"));
            actions.Add(importButton.WithClass("fab-fill"));
            Detail.Add(actions);
        }

        public void Open()
        {
            if (!started)
            {
                started = true;
                Search(null);
            }
            else
            {
                Grid.RestoreScroll();
                BeginImages();
            }
        }

        public void Hide()
        {
            Grid.SaveScroll();
            StopImages();
            ReleaseModel();
        }

        public void Dispose()
        {
            disposed = true;
            lifetime.Cancel();
            debounce?.Pause();
            ClearDetail();
            ReleaseThumbnails();
            lifetime.Dispose();
        }

        private Button CreateTagButton(string slug, string name)
        {
            var button = new Button(() => SelectTag(slug)) { text = name, name = "fab-online-tag-" + slug }
                .WithClass("fab-tag");
            tagButtons.Add(slug, button);
            return button;
        }

        private void OpenTagMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("All tags"), selectedTag.Length == 0, () => SelectTag(""));
            foreach (var tag in browseTags.OrderBy(item => item.Value, StringComparer.OrdinalIgnoreCase))
                menu.AddItem(new GUIContent(tag.Value.Replace('/', '∕')), selectedTag == tag.Key, () => SelectTag(tag.Key));
            menu.DropDown(moreTags.worldBound);
        }

        private void SelectTag(string slug)
        {
            debounce?.Pause();
            selectedTag = slug;
            UpdateTagButtons();
            Search(null);
        }

        private void FitTags(float width)
        {
            int remaining = Mathf.Max(1, Mathf.FloorToInt((width - 92) / 55));
            foreach (var pair in tagButtons)
                pair.Value.style.display = remaining-- > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateTagButtons();
        }

        private void UpdateTagButtons()
        {
            foreach (var pair in tagButtons)
                pair.Value.EnableInClassList("fab-active", selectedTag == pair.Key);
            bool moreSelected = !tagButtons.TryGetValue(selectedTag, out var current) || current.style.display.value == DisplayStyle.None;
            moreTags.text = moreSelected ? browseTags[selectedTag] + " ▾" : "More ▾";
            moreTags.tooltip = moreSelected ? browseTags[selectedTag] : "All tags";
            moreTags.EnableInClassList("fab-active", moreSelected);
        }

        private async void Search(string pageCursor)
        {
            if (disposed)
                return;
            debounce?.Pause();
            searchRequest?.Cancel();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            searchRequest = request;
            CancellationToken token = request.Token;
            cursor = pageCursor;
            previousPage.SetEnabled(false);
            nextPage.SetEnabled(false);
            resultsStatus.style.display = DisplayStyle.Flex;
            resultsStatus.text = "Searching Quixel Megascans…";
            count.text = "";
            ResetSelection();
            Grid.SetItems(Array.Empty<FabOnlineListing>(), true);
            ReleaseThumbnails();
            cachePaths.Clear();
            try
            {
                seller ??= await FabOnlineClient.GetSeller(token);
                token.ThrowIfCancellationRequested();
                var page = await FabOnlineClient.Search(seller, SearchField.value, selectedTag, cursor, token);
                token.ThrowIfCancellationRequested();
                previous = page.Previous;
                next = page.Next;
                previousPage.SetEnabled(previous != null);
                nextPage.SetEnabled(next != null);
                resultsStatus.text = page.Items.Count == 0 ? "No Quixel FBX models found." : "";
                resultsStatus.style.display = page.Items.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                count.text = FabWindow.AssetCount(page.Items.Count);
                foreach (var item in page.Items)
                    foreach (var tag in item.Tags)
                        browseTags[tag.Slug] = tag.Name;
                Grid.SetItems(page.Items, true);
                if (window.OnlineActive)
                    BeginImages();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception)
            {
                if (!token.IsCancellationRequested)
                    resultsStatus.text = exception.Message + " Use Refresh to retry.";
            }
            finally
            {
                if (ReferenceEquals(searchRequest, request))
                    searchRequest = null;
            }
        }

        private void BeginImages()
        {
            StopImages();
            imageRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            LoadVisibleThumbnails();
        }

        private void StopImages()
        {
            imageRequest?.Cancel();
            imageRequest?.Dispose();
            imageRequest = null;
            pendingImages.Clear();
        }

        public void LoadVisibleThumbnails()
        {
            if (imageRequest == null || disposed)
                return;
            foreach (var item in Grid.VisibleItems)
                if (!string.IsNullOrEmpty(item.Thumbnail) && !thumbnails.ContainsKey(item.Id) && pendingImages.Add(item.Id))
                    LoadThumbnail(item, imageRequest.Token);
        }

        private Texture Thumbnail(FabOnlineListing item) => thumbnails.TryGetValue(item.Id, out var texture) ? texture : null;

        private async void LoadThumbnail(FabOnlineListing item, CancellationToken token)
        {
            bool acquired = false;
            try
            {
                await imageSlots.WaitAsync(token);
                acquired = true;
                token.ThrowIfCancellationRequested();
                byte[] bytes = await FabOnlineClient.FetchImage(item.Thumbnail, token);
                token.ThrowIfCancellationRequested();
                thumbnails[item.Id] = MakeImage(bytes);
                Grid.RefreshImages();
                if (listing?.Id == item.Id && !detailImage)
                    photo.image = Thumbnail(item);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                if (!token.IsCancellationRequested)
                    thumbnails[item.Id] = null;
            }
            finally
            {
                if (acquired)
                    imageSlots.Release();
                if (!token.IsCancellationRequested)
                    pendingImages.Remove(item.Id);
            }
        }

        private string CachedPath(FabOnlineListing item)
        {
            var options = window.OnlineOptions;
            if (loadedModels.TryGetValue((item.Id, options.Key), out var loaded) && File.Exists(loaded.ModelPath))
                return loaded.ModelPath;
            var quality = FabTiers.Primary(options);
            var key = (item.Id, quality);
            if (!cachePaths.TryGetValue(key, out string path))
            {
                try { path = FabOnlineClient.FindCachedModel(cacheRoot, item, quality); }
                catch (IOException) { path = null; }
                catch (UnauthorizedAccessException) { path = null; }
                cachePaths[key] = path;
            }
            return path;
        }

        private (string, string) Badge(FabOnlineListing item) =>
            window.Badge(item.Id.ToString("N"), window.PrefabPath(item.Id), CachedPath(item) != null, item.IsFree);

        private void ShowMenu(FabOnlineListing item)
        {
            var menu = new GenericMenu();
            FabWindow.AddAction(menu, "Preview FBX", item.IsFree && window.CanImport, () => Preview(item));
            FabWindow.AddAction(menu, "Import Prefab", CanDrop(item), () => Drop(item, new FabDrop.Target(), window.ImportOptions));
            FabWindow.AddLocations(menu, window.PrefabPath(item.Id), CachedPath(item), item.Page);
            menu.ShowAsContext();
        }

        private void Preview(FabOnlineListing item)
        {
            if (item == null)
                return;
            Select(item);
            if (item.IsFree && !modelEditor)
                RunAssetAction(item, window.ImportOptions, null);
        }

        private async void Select(FabOnlineListing item)
        {
            if (listing == item)
            {
                window.RevealDetail();
                return;
            }
            ClearDetail();
            listing = item;
            Grid.SetSelection(item);
            window.RevealDetail();
            title.text = item.Title;
            title.tooltip = item.Title;
            OptionsChanged();
            tags.text = string.Join("  ·  ", item.Tags.Select(tag => tag.Name));
            tags.tooltip = tags.text;
            tags.style.display = item.Tags.Length == 0 ? DisplayStyle.None : StyleKeyword.Null;
            photo.image = Thumbnail(item);
            photo.tooltip = item.IsFree ? "Drag to Project or Scene" : "View license on Fab";
            UpdateActions();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            detailRequest = request;
            CancellationToken token = request.Token;
            try
            {
                JObject data = await FabOnlineClient.Details(item, token);
                token.ThrowIfCancellationRequested();
                details = data;
                string imageUrl = FabOnlineClient.SelectImage(data["medias"], 768) ?? item.Thumbnail;
                if (imageUrl != null)
                {
                    byte[] bytes = await FabOnlineClient.FetchImage(imageUrl, token);
                    token.ThrowIfCancellationRequested();
                    detailImage = MakeImage(bytes);
                    if (detailImage)
                        photo.image = detailImage;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                if (!token.IsCancellationRequested && !photo.image)
                    summary.text += "  ·  Online preview unavailable";
            }
            finally
            {
                if (ReferenceEquals(detailRequest, request))
                    detailRequest = null;
            }
        }

        public void OptionsChanged()
        {
            if (listing == null)
                return;
            var key = (listing.Id, window.OnlineOptions.Key);
            loadedModels.TryGetValue(key, out var source);
            if (modelEditor && (source == null || previewSource != source))
                ReleaseModel();
            string lod = source == null ? "" : FabLods.Describe(source, modelEditor ? modelEditor.target as GameObject : null);
            if (source != null && source.TierSources == null && source.DownloadSource != FabSource.Auto)
                lod = $"  ·  {source.DownloadSource}" + lod;
            summary.text = $"{listing.Category}  ·  FBX  ·  {(listing.IsFree ? "Free" : "View license on Fab")}{lod}";
            summary.tooltip = summary.text;
        }

        private void StartDrag(FabOnlineListing item)
        {
            var options = window.ImportOptions;
            FabDrop.Start(window, item.Title, () => CanDrop(item), target => Drop(item, target, options));
        }

        private bool CanDrop(FabOnlineListing item) =>
            !disposed && item?.IsFree == true && window.CanImport && FabImporter.Pipeline != null;

        private void Drop(FabOnlineListing item, FabDrop.Target target, FabImportOptions options)
        {
            if (item != null && CanDrop(item))
                RunAssetAction(item, options, target);
        }

        private async void RunAssetAction(FabOnlineListing item, FabImportOptions options, FabDrop.Target target)
        {
            if (disposed || !window.CanImport || !item.IsFree)
                return;
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            transfer = operation;
            CancellationToken token = operation.Token;
            string identity = item.Id.ToString("N");
            window.StartTask(identity);
            FabAsset asset = null;
            bool licenseDeclined = false;
            void Report((string Phase, float Fraction) update)
            {
                if (transfer == operation && !token.IsCancellationRequested)
                    window.DownloadStatus(update.Phase, item.Title, update.Fraction, operation.Cancel);
            }
            try
            {
                target?.Validate();
                JArray files = null;
                async Task<FabAsset> Fetch(FabSource requested, bool fallback = false, bool optional = false)
                {
                    token.ThrowIfCancellationRequested();
                    string path = FabOnlineClient.FindCachedModel(cacheRoot, item, requested);
                    var quality = requested;
                    if (path == null)
                    {
                        if (files == null)
                        {
                            Report(("Checking license for", -1));
                            JObject data = ReferenceEquals(item, listing) ? details : null;
                            data ??= await FabOnlineClient.Details(item, token);
                            token.ThrowIfCancellationRequested();
                            if (!ConfirmLicense(item, data) || !ConfirmEula())
                            {
                                licenseDeclined = true;
                                throw new OperationCanceledException(token);
                            }
                            files = await FabOnlineClient.DownloadFiles(item, token);
                            token.ThrowIfCancellationRequested();
                        }
                        var file = FabOnlineClient.ChooseFile(files, requested, fallback);
                        if (file == null)
                        {
                            if (optional)
                                return null;
                            throw new FabLods.UnavailableException($"Fab does not offer {requested} FBX for {item.Title}. Choose another source.");
                        }
                        quality = FabOnlineClient.ParseSource((string)file["name"]);
                        string label = quality == FabSource.Auto ? "FBX" : quality.ToString();
                        Report(($"Downloading {label}", -1));
                        var progress = new System.Progress<(string Phase, float Fraction)>(
                            p => Report(($"{p.Phase} {label}", p.Fraction)));
                        path = await FabOnlineClient.DownloadFile(item, cacheRoot, file, token, progress);
                    }
                    token.ThrowIfCancellationRequested();
                    cachePaths[(item.Id, quality)] = path;
                    var fileAsset = window.GetOnlineAsset(path, item);
                    fileAsset.DownloadSource = quality;
                    window.RememberDownload(fileAsset);
                    return fileAsset;
                }

                bool tiers = options.Source == FabSource.Tiers;
                if (!tiers)
                {
                    asset = await Fetch(FabTiers.Primary(options), options.Source == FabSource.Auto && options.TextureSize != 8192);
                    tiers = options.AutoLevels && !FabTiers.HasNativeLevels(asset);
                }
                if (tiers)
                {
                    var levels = new SortedDictionary<int, FabAsset>();
                    foreach (int index in FabTiers.Levels(options))
                    {
                        var part = await Fetch(FabTiers.Sources[index], optional: options.Lod < 0);
                        if (part == null)
                            continue;
                        levels.Add(index, part);
                        if (options.Lod == FabImportOptions.HighestDetail)
                            break;
                    }
                    asset = FabTiers.Combine(levels);
                }
                token.ThrowIfCancellationRequested();
                loadedModels[(item.Id, options.Key)] = asset;
                window.SetStatus("");
                if (window.OnlineActive && listing?.Id == item.Id && window.OnlineOptions.Key == options.Key)
                {
                    if (target == null)
                        ShowModel(asset);
                    OptionsChanged();
                }
            }
            catch (Exception exception)
            {
                if (!disposed)
                {
                    if (licenseDeclined)
                    {
                        window.SetStatus("");
                        return;
                    }
                    bool adjustSource = exception is FabLods.UnavailableException;
                    if (adjustSource)
                        window.ExpandImportSettings();
                    void Retry()
                    {
                        if (target == null)
                            Select(item);
                        RunAssetAction(item, adjustSource ? window.OnlineOptions : options, target);
                    }
                    string message = token.IsCancellationRequested ? $"Canceled · {item.Title}" :
                        exception is OperationCanceledException ? $"Request timed out · {item.Title}" : exception.Message;
                    window.FailTask(identity, message, Retry, token.IsCancellationRequested);
                }
                return;
            }
            finally
            {
                transfer = null;
                if (!disposed)
                    window.EndTask();
            }
            if (target != null && !disposed)
                window.ScheduleImport(asset, target, options, nextOptions => RunAssetAction(item, nextOptions, target));
        }

        internal static string LicensePrompt(JObject data)
        {
            const string unavailable = "Missing or unsupported license information. Check the listing on Fab.";
            if (data?["licenses"] is not JArray licenses || licenses.Count == 0)
                throw new InvalidOperationException(unavailable);
            var free = new List<string>();
            var paid = new List<string>();
            foreach (var entry in licenses)
            {
                if (entry is not JObject license || license["isFree"]?.Type != JTokenType.Boolean ||
                    license["name"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)license["name"]) ||
                    license["slug"]?.Type != JTokenType.String ||
                    (string)license["slug"] is not ("personal" or "professional" or "cc-by" or "cc-0"))
                    throw new InvalidOperationException(unavailable);
                ((bool)license["isFree"] ? free : paid).Add((string)license["name"]);
            }
            if (free.Count == 0)
                throw new InvalidOperationException("No free license is available. View this model on Fab.");
            return paid.Count == 0 ? null :
                $"Free: {string.Join(", ", free)}\nPaid: {string.Join(", ", paid)}\n\nDownload under the free license?";
        }

        private static bool ConfirmLicense(FabOnlineListing item, JObject data)
        {
            string prompt = LicensePrompt(data);
            return prompt == null || EditorUtility.DisplayDialog("Choose a Fab license", item.Title + "\n\n" + prompt,
                "Download", "Cancel");
        }

        private bool ConfirmEula()
        {
            if (EditorPrefs.GetBool(eulaKey))
                return true;
            int answer = EditorUtility.DisplayDialogComplex("Fab End User License Agreement",
                $"I have read and agree to the Fab End User License Agreement.\n{FabOnlineClient.EulaPage}",
                "I Agree", "Cancel", "Read Fab EULA ↗");
            if (answer == 2)
                Application.OpenURL(FabOnlineClient.EulaPage);
            if (answer != 0)
                return false;
            EditorPrefs.SetBool(eulaKey, true);
            return true;
        }

        private FabAsset previewSource;

        private void ShowModel(FabAsset asset)
        {
            ReleaseModel();
            stagingFolder = FabImporter.MakeUniqueFolder("Assets", "__UnityFabPreview");
            try
            {
                modelEditor = Editor.CreateEditor(FabImporter.CopyModel(asset.ModelPath, stagingFolder));
                previewSource = asset;
                previewButton.text = "Show Image";
                photo.style.display = DisplayStyle.None;
                modelPreview.style.display = DisplayStyle.Flex;
                previewWarmup = modelPreview.schedule.Execute(() =>
                {
                    modelPreview.MarkDirtyRepaint();
                    window.Repaint();
                }).Every(100).ForDuration(650);
            }
            catch
            {
                ReleaseModel();
                throw;
            }
        }

        public void UpdateActions()
        {
            previewButton.SetEnabled(window.CanImport && listing?.IsFree == true);
            importButton.SetEnabled(CanDrop(listing));
        }

        public void ResetSelection()
        {
            ClearDetail();
            Grid.SetSelection(null);
            window.UpdateDetail();
        }

        private void ClearDetail()
        {
            detailRequest?.Cancel();
            details = null;
            listing = null;
            photo.image = null;
            if (detailImage)
                Object.DestroyImmediate(detailImage);
            detailImage = null;
            ReleaseModel();
        }

        private void ReleaseModel()
        {
            previewWarmup?.Pause();
            previewWarmup = null;
            if (modelEditor)
                Object.DestroyImmediate(modelEditor);
            modelEditor = null;
            previewSource = null;
            previewButton.text = "Preview FBX";
            if (!string.IsNullOrEmpty(stagingFolder))
                AssetDatabase.DeleteAsset(stagingFolder);
            stagingFolder = null;
            modelPreview.style.display = DisplayStyle.None;
            photo.style.display = DisplayStyle.Flex;
        }

        private void ReleaseThumbnails()
        {
            StopImages();
            foreach (Texture2D image in thumbnails.Values)
                if (image)
                    Object.DestroyImmediate(image);
            thumbnails.Clear();
        }

        private static Texture2D MakeImage(byte[] bytes)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            if (ImageConversion.LoadImage(texture, bytes, true))
                return texture;
            Object.DestroyImmediate(texture);
            return null;
        }
    }
}
