using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnityFab.Bridge
{
    internal sealed class FabThumbnails : IDisposable
    {
        private const int CacheLimit = 80;
        private readonly Dictionary<FabAsset, Texture2D> cache = new Dictionary<FabAsset, Texture2D>();
        private FabAsset pending;
        private GameObject model;
        private string stage;
        private double requestedAt;

        public Texture Get(FabAsset asset) => cache.TryGetValue(asset, out Texture2D value) ? value : null;

        public void Update(IReadOnlyList<FabAsset> visible, string pipeline, FabAsset previewed, GameObject preview,
            double time)
        {
            if (pending != null)
            {
                if (!visible.Contains(pending) || !model)
                    ReleasePending();
                else
                {
                    Texture2D image = AssetPreview.GetAssetPreview(model);
                    if (image != null || time - requestedAt >= 2.5)
                    {
                        Texture2D copy = image ? Object.Instantiate(image) : null;
                        if (copy)
                            copy.hideFlags = HideFlags.HideAndDontSave;
                        cache[pending] = copy;
                        ReleasePending();
                        Trim(visible);
                    }
                    return;
                }
            }

            FabAsset next = visible.FirstOrDefault(asset => !cache.ContainsKey(asset));
            if (next == null)
                return;
            pending = next;
            requestedAt = time;
            try
            {
                if (ReferenceEquals(next, previewed))
                    model = preview;
                if (!model && next.ImportedPipeline == pipeline && !string.IsNullOrEmpty(next.PrefabPath))
                    model = AssetDatabase.LoadAssetAtPath<GameObject>(next.PrefabPath);
                if (!model)
                {
                    stage = FabImporter.MakeUniqueFolder("Assets", "__UnityFabThumbnail");
                    model = FabImporter.CopyModel(next.ModelPath, stage);
                }
            }
            catch (Exception)
            {
                cache[next] = null;
                ReleasePending();
                Trim(visible);
            }
        }

        public void Invalidate(FabAsset asset)
        {
            if (ReferenceEquals(asset, pending))
                ReleasePending();
            if (cache.TryGetValue(asset, out Texture2D texture) && texture)
                Object.DestroyImmediate(texture);
            cache.Remove(asset);
        }

        public void Pause() => ReleasePending();

        public void Dispose()
        {
            ReleasePending();
            foreach (Texture2D texture in cache.Values)
            {
                if (texture)
                    Object.DestroyImmediate(texture);
            }
            cache.Clear();
        }

        private void Trim(IReadOnlyList<FabAsset> visible)
        {
            if (cache.Count <= CacheLimit)
                return;
            foreach (FabAsset asset in cache.Keys.Where(asset => !visible.Contains(asset)).Take(cache.Count - CacheLimit).ToArray())
                Invalidate(asset);
        }

        private void ReleasePending()
        {
            pending = null;
            model = null;
            if (!string.IsNullOrEmpty(stage))
                AssetDatabase.DeleteAsset(stage);
            stage = null;
        }
    }
}
