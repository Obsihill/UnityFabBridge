using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
#if UNITY_6000_3_OR_NEWER
using ProjectDropId = UnityEngine.EntityId;
#else
using ProjectDropId = System.Int32;
#endif

namespace UnityFab.Bridge
{
    [InitializeOnLoad]
    internal static class FabDrop
    {
        private const string DragKey = "UnityFab.Bridge.Fbx";

        static FabDrop()
        {
#if UNITY_6000_3_OR_NEWER
            DragAndDrop.AddDropHandlerV2(ProjectDrop);
            DragAndDrop.AddDropHandlerV2(SceneDrop);
#else
            DragAndDrop.AddDropHandler(ProjectDrop);
            DragAndDrop.AddDropHandler(SceneDrop);
#endif
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
#if UNITY_6000_3_OR_NEWER
                DragAndDrop.RemoveDropHandlerV2(ProjectDrop);
                DragAndDrop.RemoveDropHandlerV2(SceneDrop);
#else
                DragAndDrop.RemoveDropHandler(ProjectDrop);
                DragAndDrop.RemoveDropHandler(SceneDrop);
#endif
            };
        }

        private sealed class Drag
        {
            public FabWindow Window;
            public Func<bool> CanImport;
            public Action<Target> Import;
        }

        // Keep the actual drop destination for the whole transfer, including an explicit retry.
        internal sealed class Target
        {
            public readonly string Pipeline = FabImporter.Pipeline;
            public readonly string Folder;
            private readonly bool placeInScene;
            private readonly Scene scene;
            private readonly Vector3 position;
            private readonly Transform parent;

            public Target(string folder = null) => Folder = folder;

            public Target(Scene scene, Vector3 position, Transform parent)
            {
                placeInScene = true;
                this.scene = scene;
                this.position = position;
                this.parent = parent;
            }

            public void Validate()
            {
                if (Pipeline == null || Pipeline != FabImporter.Pipeline)
                    throw new InvalidOperationException("Select the original render pipeline or drop the asset again.");
                if (Folder != null && !FabImporter.IsAssetFolder(Folder))
                    throw new InvalidOperationException("The destination folder is missing. Choose another folder.");
                if (placeInScene && (!scene.IsValid() || !scene.isLoaded || EditorApplication.isPlayingOrWillChangePlaymode ||
                    (!ReferenceEquals(parent, null) && (!parent || parent.gameObject.scene != scene))))
                    throw new InvalidOperationException("The scene or parent changed. Drop the asset again.");
            }

            public void Complete(GameObject prefab)
            {
                Validate();
                if (placeInScene)
                    Place(prefab, scene, position, parent);
                else
                    Reveal(prefab);
            }

            public static void Reveal(GameObject prefab)
            {
                Selection.activeObject = prefab;
                EditorGUIUtility.PingObject(prefab);
            }
        }

        public static void Start(FabWindow window, FabAsset asset)
        {
            var settings = window.ImportOptions;
            Start(window, asset.Title, () => window.CanImport, target => window.ScheduleImport(asset, target, settings));
        }

        public static void Start(FabWindow window, string title, Func<bool> canImport,
            Action<Target> import)
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(DragKey, new Drag { Window = window, CanImport = canImport, Import = import });
            DragAndDrop.StartDrag(title);
        }

        private static DragAndDropVisualMode ProjectDrop(ProjectDropId id, string path, bool perform)
        {
            if (DragAndDrop.GetGenericData(DragKey) is not Drag drag || !drag.Window)
                return DragAndDropVisualMode.None;
            if (string.IsNullOrEmpty(path))
                path = "Assets";
            path = path.Replace('\\', '/');
            if (!FabImporter.IsAssetFolder(path))
                path = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!FabImporter.IsAssetFolder(path) || FabImporter.Pipeline == null || !drag.CanImport())
                return DragAndDropVisualMode.Rejected;
            if (perform)
            {
                DragAndDrop.SetGenericData(DragKey, null);
                drag.Import(new Target(path));
            }
            return DragAndDropVisualMode.Copy;
        }

        private static DragAndDropVisualMode SceneDrop(Object target, Vector3 position, Vector2 viewportPosition,
            Transform parent, bool perform)
        {
            if (DragAndDrop.GetGenericData(DragKey) is not Drag drag || !drag.Window)
                return DragAndDropVisualMode.None;
            if (FabImporter.Pipeline == null || EditorApplication.isPlayingOrWillChangePlaymode || !drag.CanImport())
                return DragAndDropVisualMode.Rejected;
            Scene scene = parent ? parent.gameObject.scene
                : PrefabStageUtility.GetCurrentPrefabStage()?.scene ?? SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
                return DragAndDropVisualMode.Rejected;
            if (perform)
            {
                DragAndDrop.SetGenericData(DragKey, null);
                drag.Import(new Target(scene, position, parent));
            }
            return DragAndDropVisualMode.Copy;
        }

        internal static GameObject Place(GameObject prefab, Scene scene, Vector3 position, Transform parent)
        {
            if (!scene.IsValid() || !scene.isLoaded || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new System.InvalidOperationException("The target scene closed before the FBX could be placed.");
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            if (parent && parent.gameObject.scene == scene)
                instance.transform.SetParent(parent, true);
            instance.transform.position = position;
            Undo.RegisterCreatedObjectUndo(instance, $"Place {prefab.name}");
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = instance;
            return instance;
        }
    }

    internal sealed class FabThumbnailDrag : PointerManipulator
    {
        private readonly Func<bool> canDrag;
        private readonly Action startDrag;
        private readonly Action select;
        private readonly Action preview;
        private bool doubleClick;
        private int pointer = -1;
        private Vector2 start;

        public FabThumbnailDrag(Func<bool> canDrag, Action startDrag, Action select = null, Action preview = null)
        {
            this.canDrag = canDrag;
            this.startDrag = startDrag;
            this.select = select;
            this.preview = preview;
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(PointerDown);
            target.RegisterCallback<PointerMoveEvent>(PointerMove);
            target.RegisterCallback<PointerUpEvent>(PointerUp);
            target.RegisterCallback<PointerCaptureOutEvent>(CaptureLost);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            Release();
            target.UnregisterCallback<PointerDownEvent>(PointerDown);
            target.UnregisterCallback<PointerMoveEvent>(PointerMove);
            target.UnregisterCallback<PointerUpEvent>(PointerUp);
            target.UnregisterCallback<PointerCaptureOutEvent>(CaptureLost);
        }

        private void PointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || pointer >= 0 || !canDrag())
                return;
            pointer = evt.pointerId;
            start = evt.position;
            doubleClick = evt.clickCount == 2 && preview != null;
            target.CapturePointer(pointer);
            evt.StopImmediatePropagation();
        }

        private void PointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId != pointer || ((Vector2)evt.position - start).sqrMagnitude < 16)
                return;
            Release();
            if (canDrag())
                startDrag();
            evt.StopImmediatePropagation();
        }

        private void PointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId != pointer || evt.button != 0)
                return;
            Release();
            if (target.worldBound.Contains(evt.position))
                (doubleClick ? preview : select)?.Invoke();
            evt.StopImmediatePropagation();
        }

        private void CaptureLost(PointerCaptureOutEvent evt)
        {
            if (evt.pointerId == pointer)
                pointer = -1;
        }

        private void Release()
        {
            int id = pointer;
            pointer = -1;
            if (id >= 0 && target.HasPointerCapture(id))
                target.ReleasePointer(id);
        }
    }
}
