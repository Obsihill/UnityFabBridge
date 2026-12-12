using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityFab.Bridge
{
    internal sealed class FabFeedback
    {
        public readonly VisualElement View = new VisualElement { name = "fab-status" }.WithClass("fab-status");
        private readonly Label message = new Label().WithClass("fab-status-message");
        private readonly Button actionButton;
        private readonly Button closeButton;
        private readonly ProgressBar progress = new ProgressBar { lowValue = 0, highValue = 100 };
        private readonly Image icon = new Image().WithClass("fab-status-icon");
        private Action action;

        public FabFeedback()
        {
            var row = new VisualElement().WithClass("fab-row");
            row.Add(icon);
            row.Add(message);
            actionButton = new Button(() => action?.Invoke()) { name = "fab-status-action" };
            closeButton = FabWindow.CloseButton(() => Show(""));
            row.Add(actionButton);
            row.Add(closeButton);
            View.Add(row);
            View.Add(progress);
            View.style.display = DisplayStyle.None;
            message.RegisterCallback<ClickEvent>(_ =>
                EditorUtility.DisplayDialog("FabBridge", message.tooltip, "OK"));
        }

        public void Show(string text, HelpBoxMessageType type = HelpBoxMessageType.Info, string button = null,
            Action onClick = null, bool working = false, float fraction = -1)
        {
            action = onClick;
            View.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
            message.tooltip = text;
            message.text = fraction < 0 ? text : $"{Mathf.RoundToInt(fraction * 100)}%  {text}";
            icon.image = type switch
            {
                HelpBoxMessageType.Error => EditorGUIUtility.IconContent("console.erroricon.sml").image,
                HelpBoxMessageType.Warning => EditorGUIUtility.IconContent("console.warnicon.sml").image,
                _ => null
            };
            icon.style.display = icon.image ? DisplayStyle.Flex : DisplayStyle.None;
            actionButton.text = button;
            actionButton.style.display = action == null ? DisplayStyle.None : DisplayStyle.Flex;
            closeButton.style.display = working ? DisplayStyle.None : DisplayStyle.Flex;
            progress.style.display = fraction < 0 ? DisplayStyle.None : DisplayStyle.Flex;
            progress.value = Mathf.Clamp01(fraction) * 100;
        }
    }
}
