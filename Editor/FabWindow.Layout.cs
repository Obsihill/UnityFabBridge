using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityFab.Bridge
{
    internal sealed partial class FabWindow
    {
        internal static void SetSearchHint(TextField field, string hint)
        {
#if UNITY_6000_0_OR_NEWER
            field.textEdition.placeholder = hint;
#else
            // Keep the hint out of the query and let pointer events reach the input.
            var label = new Label(hint) { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.left = 4;
            label.style.right = 2;
            label.style.top = 0;
            label.style.bottom = 0;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.overflow = Overflow.Hidden;
            label.style.opacity = 0.6f;
            field.Add(label);
            bool fieldHasFocus = false;
            void UpdateHint() => label.style.display = string.IsNullOrEmpty(field.value) && !fieldHasFocus
                ? DisplayStyle.Flex : DisplayStyle.None;
            field.RegisterValueChangedCallback(_ => UpdateHint());
            field.RegisterCallback<FocusInEvent>(_ => { fieldHasFocus = true; UpdateHint(); });
            field.RegisterCallback<FocusOutEvent>(_ => { fieldHasFocus = false; UpdateHint(); });
            UpdateHint();
#endif
        }

        private ToolbarToggle onlineTab;
        private ToolbarToggle localTab;
        private ToolbarMenu settings;
        private ToolbarSearchField localSearch;
        private VisualElement connection;
        private VisualElement localHeader;
        private VisualElement localCatalog;
        private VisualElement catalog;
        private VisualElement inspector;
        private TwoPaneSplitView split;
        private Foldout optionsFoldout;
        private bool detailOpen;
        private bool detailOnly;
        private bool stacked;
        private int thumbnailSize;
        private string preferences;
        private string receiverError;
        private const int MinSplitHeight = 216;

        private void LoadPreferences()
        {
            preferences = "UnityFab.Bridge." + Hash128.Compute(Application.dataPath) + ".";
            showOnline = EditorPrefs.GetBool(preferences + "Online", true);
            thumbnailSize = Mathf.Clamp(EditorPrefs.GetInt(preferences + "Size", 108), 64, 192);
            var options = new FabImportOptions(EditorPrefs.GetInt(preferences + "Texture", textureSize),
                EditorPrefs.GetInt(preferences + "LOD", lodSelection), EditorPrefs.GetInt(preferences + "First", firstLod),
                EditorPrefs.GetInt(preferences + "Last", lastLod));
            textureSize = options.TextureSize;
            fabSource = (FabSource)Mathf.Clamp(EditorPrefs.GetInt(preferences + "FabSource", (int)fabSource), 0, (int)FabSource.Tiers);
            lodSelection = options.Lod;
            firstLod = options.FirstLod;
            lastLod = options.LastLod;
        }

        private void OptionsChanged()
        {
            EditorPrefs.SetInt(preferences + "Texture", textureSize);
            EditorPrefs.SetInt(preferences + "FabSource", (int)fabSource);
            EditorPrefs.SetInt(preferences + "LOD", lodSelection);
            EditorPrefs.SetInt(preferences + "First", firstLod);
            EditorPrefs.SetInt(preferences + "Last", lastLod);
            RefreshSummary();
            RefreshBadges();
            online?.OptionsChanged();
            if (!showOnline && selected != null && previewModel &&
                string.IsNullOrEmpty(stagingFolder) && AssetDatabase.GetAssetPath(previewModel) != PrefabPath(selected))
            {
                ReleasePreview();
                ShowAsset(selected);
            }
        }

        private void RefreshSummary()
        {
            var current = ImportOptions;
            string lod = current.Lod switch
            {
                FabImportOptions.KeepLods => "Source LODs",
                FabImportOptions.HighestDetail => "Highest detail",
                FabImportOptions.LodRange => $"LOD {current.FirstLod}–{current.LastLod}",
                _ => $"LOD {current.Lod} only"
            };
            string prefix = rootVisualElement.ClassListContains("fab-narrow") ? "" : "Import Settings  ·  ";
            if (current.Source == FabSource.Tiers && current.Lod == FabImportOptions.KeepLods)
                lod = "All levels";
            if (current.Source != FabSource.Auto)
                prefix = FabImportOptions.SourceLabel(current.Source) + "  ·  ";
            optionsFoldout.text = $"{prefix}{FabImportOptions.TextureLabel(current.TextureSize)}  ·  {lod}";
        }

        public void CreateGUI()
        {
            online?.Dispose();
            importing = false;
            activeAsset = null;
            ReleasePreview();
            var root = rootVisualElement;
            root.Clear();
            root.AddToClassList("fab-window");
            root.UnregisterCallback<GeometryChangedEvent>(OnWindowResize);
            root.RegisterCallback<GeometryChangedEvent>(OnWindowResize);
            root.UnregisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            var styles = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            if (styles && !root.styleSheets.Contains(styles))
                root.styleSheets.Add(styles);

            pipeline = FabImporter.Pipeline;
            stacked = position.width < StackedWidth;
            BuildToolbar(root);
            localHeader = new VisualElement().WithClass("fab-controls");
            localCatalog = new VisualElement().WithClass("fab-catalog");
            BuildLibrary(localHeader, localCatalog);
            online = new FabOnlineBrowser(this, thumbnailSize);
            root.Add(localHeader);
            root.Add(online.Header);
            optionsFoldout = new Foldout { name = "fab-options", value = false, tooltip = "Import settings" }
                .WithClass("fab-options");
            optionsFoldout.Add(BuildImportOptions());
            root.Add(optionsFoldout);

            catalog = new VisualElement().WithClass("fab-catalog");
            catalog.Add(localCatalog);
            catalog.Add(online.View);
            inspector = new VisualElement().WithClass("fab-inspector");
            detail = BuildLocalDetail();
            inspector.Add(detail);
            inspector.Add(online.Detail);
            detailOpen = false;
            detailOnly = false;
            split = new TwoPaneSplitView(1, SplitSize(), Orientation) { name = "fab-split" }.WithClass("fab-split");
            split.Add(catalog);
            split.Add(inspector);
            root.Add(split);
            split.CollapseChild(1);
            split.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                split.EnableInClassList("fab-short", evt.newRect.height < MinSplitHeight);
                UpdateDetail();
            });
            // Persist only deliberate splitter adjustments. Automatic shrinking while docking is transient.
            bool resizing = false;
            split.RegisterCallback<PointerDownEvent>(evt =>
            {
                var target = evt.target as VisualElement;
                resizing = detailOpen && !detailOnly && target != null && !inspector.Contains(target) &&
                    !catalog.Contains(target) && target != inspector && target != catalog;
            }, TrickleDown.TrickleDown);
            split.RegisterCallback<PointerUpEvent>(_ =>
            {
                if (!resizing || !detailOpen || detailOnly)
                    return;
                resizing = false;
                float size = stacked ? inspector.layout.height : inspector.layout.width;
                if (size > 0)
                    EditorPrefs.SetFloat(SplitKey, size);
            }, TrickleDown.TrickleDown);

            feedback = new FabFeedback();
            root.Add(feedback.View);
            root.Add(BuildFooter());
            ApplyWidth(position.width);
            RefreshList();
            selected = libraryAssets.Find(asset => asset.ModelPath == selectedPath);
            grid.SetSelection(selected);
            SwitchTab(showOnline, true);
            if (!paused && receiver == null)
                StartReceiver();
            else
                RefreshConnection();
        }

        private string SplitKey => preferences + (stacked ? "PreviewHeight" : "PreviewWidth");
        private TwoPaneSplitViewOrientation Orientation => stacked
            ? TwoPaneSplitViewOrientation.Vertical : TwoPaneSplitViewOrientation.Horizontal;

        private float SplitSize()
        {
            float extent = stacked ? position.height - 140 : position.width;
            float minimum = stacked ? 130 : 215;
            float limit = Mathf.Max(minimum, extent - (stacked ? 88 : 190));
            return Mathf.Clamp(EditorPrefs.GetFloat(SplitKey, stacked ? 215 : 300), minimum, limit);
        }

        private void BuildToolbar(VisualElement root)
        {
            var toolbar = new Toolbar();
            onlineTab = new ToolbarToggle { name = "fab-quixel-online", text = "Quixel Online" };
            localTab = new ToolbarToggle { name = "fab-local-library", text = "Local Library" };
            onlineTab.RegisterValueChangedCallback(_ => SwitchTab(true));
            localTab.RegisterValueChangedCallback(_ => SwitchTab(false));
            toolbar.Add(onlineTab);
            toolbar.Add(localTab);
            toolbar.Add(new ToolbarSpacer { flex = true });
            pipelineLabel = new Label().WithClass("fab-pipeline");
            toolbar.Add(pipelineLabel);
            settings = new ToolbarMenu { text = "Settings", name = "fab-settings" };
            settings.menu.AppendAction("Open FBX…", _ => OpenFbx());
            settings.menu.AppendAction("Download folder…", _ => ChooseFolder());
            settings.menu.AppendSeparator();
            settings.menu.AppendAction("Launcher connection…", _ =>
                connection.style.display = connection.style.display.value == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None);
            settings.menu.AppendAction("Listen", _ => ToggleReceiver(), _ => receiver == null
                ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            settings.menu.AppendAction("Pause", _ => ToggleReceiver(), _ => receiver != null
                ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            toolbar.Add(settings);
            root.Add(toolbar);

            connection = new VisualElement().WithClass("fab-row");
            connection.style.display = DisplayStyle.None;
            receiverLabel = new Label().WithClass("fab-fill");
            connection.Add(receiverLabel);
            var portField = new IntegerField { name = "fab-port", value = port, isDelayed = true, tooltip = "Launcher socket port" };
            portField.style.width = 62;
            portField.RegisterValueChangedCallback(change =>
            {
                port = Mathf.Clamp(change.newValue, 1024, 65535);
                portField.SetValueWithoutNotify(port);
                EditorPrefs.SetInt(PortKey, port);
                if (!paused)
                    StartReceiver();
            });
            connection.Add(portField);
            connectButton = new Button(ToggleReceiver);
            connection.Add(connectButton);
            connection.Add(CloseButton(() => connection.style.display = DisplayStyle.None));
            root.Add(connection);
        }

        internal static Button CloseButton(Action close) =>
            new Button(close) { text = "×", tooltip = "Close" }.WithClass("fab-close");

        private VisualElement BuildFooter()
        {
            var footer = new Toolbar();
            listHeading = new Label().WithClass("fab-count");
            footer.Add(listHeading);
            removeSelection = new ToolbarButton(RemoveSelectedFromLibrary)
                { name = "fab-remove-selection", tooltip = "Hide selected assets from this library. Files are preserved." };
            footer.Add(removeSelection);
            footer.Add(online.Paging);
            footer.Add(new ToolbarSpacer { flex = true });
            var size = new SliderInt(64, 192) { value = thumbnailSize, name = "fab-thumbnail-size",
                tooltip = "Thumbnail size · Move left for list view" }.WithClass("fab-size");
            size.RegisterValueChangedCallback(evt =>
            {
                thumbnailSize = evt.newValue;
                grid.SetSize(thumbnailSize);
                online.Grid.SetSize(thumbnailSize);
                EditorPrefs.SetInt(preferences + "Size", thumbnailSize);
            });
            footer.Add(size);
            return footer;
        }

        private void SwitchTab(bool openOnline, bool initial = false)
        {
            onlineTab.SetValueWithoutNotify(openOnline);
            localTab.SetValueWithoutNotify(!openOnline);
            if (!initial && openOnline == showOnline)
                return;
            if (!initial)
            {
                if (openOnline)
                {
                    grid.SaveScroll();
                    ReleasePreview();
                    thumbnails.Pause();
                }
                else
                    online.Hide();
            }

            showOnline = openOnline;
            refreshLodFields();
            RefreshSummary();
            RefreshBadges();
            EditorPrefs.SetBool(preferences + "Online", openOnline);
            localHeader.style.display = localCatalog.style.display = listHeading.style.display =
                openOnline ? DisplayStyle.None : DisplayStyle.Flex;
            online.Header.style.display = online.View.style.display = online.Paging.style.display =
                openOnline ? DisplayStyle.Flex : DisplayStyle.None;
            if (openOnline)
                online.Open();
            else
            {
                if (selected != null)
                    ShowAsset(selected);
                grid.RestoreScroll();
            }
            UpdateDetail();
            RefreshPipeline();
        }

        internal void UpdateDetail()
        {
            float height = split.layout.height;
            // A short dock has room for either the grid or the preview. The close button returns to the grid.
            bool open = (showOnline ? online.HasSelection : selected != null) && (float.IsNaN(height) || height >= 96);
            bool only = open && stacked && height < MinSplitHeight;
            detail.style.display = showOnline ? DisplayStyle.None : DisplayStyle.Flex;
            online.Detail.style.display = showOnline ? DisplayStyle.Flex : DisplayStyle.None;
            if (open == detailOpen && only == detailOnly)
                return;
            if (detailOnly || !detailOpen)
                split.UnCollapse();
            detailOpen = open;
            detailOnly = only;
            if (!open)
                split.CollapseChild(1);
            else if (only)
                split.CollapseChild(0);
            else
                split.fixedPaneInitialDimension = SplitSize();
        }

        internal void RevealDetail()
        {
            if (split.layout.height < 96)
            {
                connection.style.display = DisplayStyle.None;
                optionsFoldout.value = false;
            }
            UpdateDetail();
        }

        private void OnWindowResize(GeometryChangedEvent change)
        {
            rootVisualElement.EnableInClassList("fab-shallow", change.newRect.height < 300);
            ApplyWidth(change.newRect.width);
        }

        private void ApplyWidth(float width)
        {
            bool narrow = width < 360;
            rootVisualElement.EnableInClassList("fab-narrow", narrow);
            rootVisualElement.EnableInClassList("fab-compact", width < 800);
            rootVisualElement.EnableInClassList("fab-stacked", width < StackedWidth);
            settings.text = narrow ? "…" : "Settings";
            localTab.text = narrow ? "Local" : "Local Library";
            folderCaption.style.display = narrow || string.IsNullOrEmpty(folderLibrary.Folder)
                ? DisplayStyle.None : DisplayStyle.Flex;
            RefreshSummary();
            if (stacked == (width < StackedWidth))
                return;
            stacked = width < StackedWidth;
            split.orientation = Orientation;
            split.fixedPaneInitialDimension = SplitSize();
            if (!detailOpen)
                split.CollapseChild(1);
            UpdateDetail();
        }

        private void OnKey(KeyDownEvent evt)
        {
            var target = evt.target as VisualElement;
            if (target == null || target is TextField || target is IntegerField ||
                target.GetFirstAncestorOfType<TextField>() != null || target.GetFirstAncestorOfType<IntegerField>() != null)
                return;
            if (evt.actionKey && evt.keyCode == KeyCode.F)
            {
                var field = showOnline ? online.SearchField : localSearch;
                field.Q<TextField>()?.Focus();
            }
            else if (evt.keyCode == KeyCode.Escape)
            {
                if (connection.style.display.value != DisplayStyle.None)
                    connection.style.display = DisplayStyle.None;
                else if (optionsFoldout.value)
                    optionsFoldout.value = false;
                else if (showOnline)
                    online.ResetSelection();
                else
                    ShowAsset(null);
            }
            else if (evt.keyCode == KeyCode.Delete && !showOnline && selected != null &&
                (target == grid.View || grid.View.Contains(target)))
                RemoveSelectedFromLibrary();
            else
                return;
            evt.StopImmediatePropagation();
        }

        private VisualElement BuildLocalDetail()
        {
            var panel = new VisualElement().WithClass("fab-detail");
            var heading = new VisualElement().WithClass("fab-row");
            assetTitle = new Label().WithClass("fab-asset-title");
            heading.Add(assetTitle);
            heading.Add(CloseButton(() => ShowAsset(null)));
            panel.Add(heading);
            assetDetail = new Label().WithClass("fab-detail-copy");
            assetTags = new Label().WithClass("fab-asset-tags");
            panel.Add(assetDetail);
            panel.Add(assetTags);
            preview = new IMGUIContainer(DrawPreview).WithClass("fab-preview");
            panel.Add(preview);
            var actions = new VisualElement().WithClass("fab-actions");
            importButton = new Button(() => ScheduleImport(selected, new FabDrop.Target(), ImportOptions))
                { text = "Import Prefab" }.WithClass("fab-fill");
            actions.Add(importButton);
            removeButton = new Button(RemoveSelectedFromLibrary) { text = "Remove from Library", name = "fab-library-remove",
                tooltip = "Hide this asset from the library. Files and imported prefabs are preserved." };
            actions.Add(removeButton);
            panel.Add(actions);
            return panel;
        }
    }
}
