using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityFab.Bridge
{
    // A recycled ListView row contains one list item or as many tiles as fit in the viewport.
    internal sealed class FabAssetGrid<T> where T : class
    {
        private readonly List<int> rows = new List<int>();
        private readonly HashSet<Card> boundCards = new HashSet<Card>();
        private readonly Func<T, string> title;
        private readonly Func<T, string> category;
        private readonly Func<T, Texture> thumbnail;
        private readonly Func<T, (string Icon, string Tooltip)> badge;
        private readonly Action<T> select;
        private readonly Action<T> preview;
        private readonly Func<T, bool> canDrag;
        private readonly Action<T> drag;
        private readonly Action<T> context;
        private readonly bool multiSelect;
        private readonly HashSet<T> selection = new HashSet<T>();
        private T anchor;
        public IReadOnlyCollection<T> Selection => selection;
        public bool IsSelected(T item) => item != null && selection.Contains(item);
        private readonly ScrollView scroll;
        private IReadOnlyList<T> assets = Array.Empty<T>();
        private T selected;
        private int columns = 1;
        private int size;
        private float savedOffset;

        public ListView View { get; }
        private bool ListMode => size == 64;
        public IEnumerable<T> VisibleItems
        {
            get
            {
                foreach (var card in boundCards)
                    if (card.Item != null && card.View.worldBound.Overlaps(scroll.contentViewport.worldBound))
                        yield return card.Item;
            }
        }

        public FabAssetGrid(int thumbnailSize, Func<T, string> title, Func<T, string> category, Func<T, Texture> thumbnail,
            Func<T, (string Icon, string Tooltip)> badge, Action<T> select, Action<T> preview,
            Func<T, bool> canDrag, Action<T> drag, Action<T> context, bool multiSelect = false)
        {
            this.title = title;
            this.category = category;
            this.thumbnail = thumbnail;
            this.badge = badge;
            this.select = select;
            this.preview = preview;
            this.canDrag = canDrag;
            this.drag = drag;
            this.context = context;
            this.multiSelect = multiSelect;
            size = thumbnailSize;
            View = new ListView(rows, RowHeight, () => new VisualElement().WithClass("fab-grid-row"), BindRow)
            {
                selectionType = SelectionType.None,
                unbindItem = UnbindRow,
                focusable = true
            }.WithClass("fab-grid");
            scroll = View.Q<ScrollView>();
            View.RegisterCallback<GeometryChangedEvent>(evt => Resize(evt.newRect.width, size));
            View.RegisterCallback<KeyDownEvent>(Navigate, TrickleDown.TrickleDown);
        }

        private int RowHeight => ListMode ? 24 : size + 12;
        public void SetSize(int value) => Resize(View.contentRect.width, value);

        private void Resize(float width, int value)
        {
            int count = value == 64 || float.IsNaN(width) ? 1 : Mathf.Max(1, Mathf.FloorToInt((width - 16) / value));
            if (columns == count && size == value)
                return;
            int anchor = Mathf.FloorToInt(scroll.scrollOffset.y / RowHeight) * columns;
            columns = count;
            size = value;
            View.fixedItemHeight = RowHeight;
            RefreshRows();
            if (anchor > 0 && anchor < assets.Count)
                View.ScrollToItem(anchor / columns);
        }

        public void SetItems(IReadOnlyList<T> items, bool resetScroll = false)
        {
            assets = items;
            if (selection.Count != 0)
            {
                var retained = new HashSet<T>(items);
                selection.IntersectWith(retained);
                if (anchor != null && !retained.Contains(anchor))
                    anchor = null;
                if (!IsSelected(selected))
                    selected = null;
            }
            if (resetScroll)
            {
                savedOffset = 0;
                scroll.scrollOffset = Vector2.zero;
            }
            RefreshRows();
        }

        public void SaveScroll() => savedOffset = scroll.scrollOffset.y;

        public void RestoreScroll()
        {
            float offset = savedOffset;
            View.schedule.Execute(() => scroll.scrollOffset = new Vector2(0, offset));
        }

        public void SetSelection(T item)
        {
            if (item == null || item != selected)
            {
                selection.Clear();
                if (item != null)
                    selection.Add(item);
                anchor = item;
            }
            selected = item;
            foreach (var card in boundCards)
                card.UpdateSelection();
        }

        private int IndexOf(T item)
        {
            for (int i = 0; i < assets.Count; i++)
                if (assets[i] == item)
                    return i;
            return -1;
        }

        internal void Choose(T item, bool extend, bool toggle)
        {
            int start = multiSelect && extend && anchor != null ? IndexOf(anchor) : -1;
            if (start >= 0)
            {
                int end = IndexOf(item);
                if (end < 0)
                    return;
                if (!toggle)
                    selection.Clear();
                for (int i = Math.Min(start, end); i <= Math.Max(start, end); ++i)
                    selection.Add(assets[i]);
            }
            else if (multiSelect && toggle)
            {
                if (!selection.Add(item))
                {
                    selection.Remove(item);
                    item = null;
                    foreach (var candidate in assets)
                        if (selection.Contains(candidate))
                        {
                            item = candidate;
                            break;
                        }
                }
                anchor = item;
            }
            else
            {
                selection.Clear();
                selection.Add(item);
                anchor = item;
            }
            selected = item;
            SetSelection(item);
            select(item);
        }

        public void RefreshBadges()
        {
            foreach (var card in boundCards)
                card.UpdateBadge();
        }

        public void RefreshImages()
        {
            foreach (var card in boundCards)
                card.UpdateImage();
        }

        private void Navigate(KeyDownEvent evt)
        {
            if (assets.Count == 0 || evt.altKey)
                return;
            if (evt.actionKey)
            {
                if (multiSelect && evt.keyCode == KeyCode.A)
                {
                    anchor = assets[0];
                    Choose(assets[assets.Count - 1], true, false);
                    evt.StopImmediatePropagation();
                }
                return;
            }
            int index = IndexOf(selected);
            int delta;
            switch (evt.keyCode)
            {
                case KeyCode.LeftArrow: delta = -1; break;
                case KeyCode.RightArrow: delta = 1; break;
                case KeyCode.DownArrow: delta = columns; break;
                case KeyCode.UpArrow: delta = -columns; break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    preview(assets[Math.Max(index, 0)]);
                    evt.StopImmediatePropagation();
                    return;
                default: return;
            }
            index = index < 0 ? 0 : Mathf.Clamp(index + delta, 0, assets.Count - 1);
            Choose(assets[index], evt.shiftKey, false);
            View.ScrollToItem(index / columns);
            evt.StopImmediatePropagation();
        }

        private void RefreshRows()
        {
            rows.Clear();
            for (int start = 0; start < assets.Count; start += columns)
                rows.Add(start);
            View.RefreshItems();
        }

        private void BindRow(VisualElement row, int index)
        {
            // ListView updates fixedItemHeight for new rows, but recycled rows can retain the previous size.
            row.style.height = RowHeight;
            int start = rows[index];
            while (row.childCount < columns)
                row.Add(new Card(this).View);
            while (row.childCount > columns)
            {
                var extra = row[row.childCount - 1];
                boundCards.Remove((Card)extra.userData);
                extra.RemoveFromHierarchy();
            }
            for (int column = 0; column < columns; column++)
            {
                int offset = start + column;
                var card = (Card)row[column].userData;
                card.Bind(offset < assets.Count ? assets[offset] : null);
                boundCards.Add(card);
            }
        }

        private void UnbindRow(VisualElement row, int index)
        {
            foreach (var element in row.Children())
            {
                var card = (Card)element.userData;
                card.Bind(null);
                boundCards.Remove(card);
            }
        }

        private sealed class Card
        {
            private readonly FabAssetGrid<T> grid;
            private readonly Image image = new Image { scaleMode = ScaleMode.ScaleToFit }.WithClass("fab-card-image");
            private readonly Label name = new Label().WithClass("fab-card-title");
            private readonly Label kind = new Label().WithClass("fab-card-category");
            private readonly Image indicator = new Image { scaleMode = ScaleMode.ScaleToFit }.WithClass("fab-badge");
            public readonly VisualElement View = new VisualElement().WithClass("fab-card");
            public T Item { get; private set; }
            private bool extend;
            private bool toggle;

            public Card(FabAssetGrid<T> grid)
            {
                this.grid = grid;
                View.userData = this;
                View.Add(image);
                View.Add(name);
                View.Add(kind);
                View.Add(indicator);
                foreach (var child in View.Children())
                    child.pickingMode = PickingMode.Ignore;

                View.RegisterCallback<PointerDownEvent>(evt =>
                {
                    extend = grid.multiSelect && evt.shiftKey;
                    toggle = grid.multiSelect && evt.actionKey;
                });
                View.AddManipulator(new FabThumbnailDrag(() => Item != null && grid.canDrag(Item),
                    () => grid.drag(Item), () => Activate(false), () => Activate(true)));
                // Read-only cards can still be selected, including while another item is downloading.
                View.RegisterCallback<PointerUpEvent>(evt =>
                {
                    if (Item != null && evt.button == 0 && !grid.canDrag(Item))
                        Activate(false);
                });
                View.RegisterCallback<ContextClickEvent>(evt =>
                {
                    if (Item == null)
                        return;
                    grid.View.Focus();
                    grid.context(Item);
                    evt.StopPropagation();
                });
            }

            private void Activate(bool open)
            {
                if (Item == null)
                    return;
                grid.View.Focus();
                // Opening the preview can reflow the grid between the two clicks.
                if (open && Item == grid.selected && !extend && !toggle)
                    grid.preview(Item);
                else
                    grid.Choose(Item, extend, toggle);
            }

            public void Bind(T item)
            {
                Item = item;
                View.style.visibility = item == null ? Visibility.Hidden : Visibility.Visible;
                View.EnableInClassList("fab-list-item", grid.ListMode);
                name.text = item == null ? "" : grid.title(item);
                kind.text = item == null ? "" : grid.category(item);
                UpdateSelection();
                UpdateImage();
                UpdateBadge();
            }

            public void UpdateSelection() =>
                View.EnableInClassList("fab-card-selected", grid.IsSelected(Item));

            public void UpdateImage()
            {
                Texture texture = Item == null ? null : grid.thumbnail(Item);
                if (Item != null && !texture)
                    texture = AssetPreview.GetMiniTypeThumbnail(typeof(Mesh));
                if (image.image != texture)
                    image.image = texture;
            }

            public void UpdateBadge()
            {
                if (Item == null)
                    return;
                var state = grid.badge(Item);
                indicator.image = string.IsNullOrEmpty(state.Icon) ? null : EditorGUIUtility.FindTexture(state.Icon);
                indicator.style.display = indicator.image ? DisplayStyle.Flex : DisplayStyle.None;
                View.tooltip = name.text + "  ·  " + kind.text + "\n" + state.Tooltip;
            }
        }
    }
}
