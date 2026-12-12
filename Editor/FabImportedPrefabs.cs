using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace UnityFab.Bridge
{
    internal static class FabImportedPrefabs
    {
        private const string ListingPrefix = "UnityFabQuixel_";
        private const string UnmatchedPrefix = "UnityFabUnmatched_";

        public static GameObject Find(FabAsset asset, string destination, string pipeline, FabImportOptions options,
            out int unmatchedMaterials)
        {
            unmatchedMaterials = 0;
            string label = ImportLabel(asset, pipeline, options);
            if (asset.ImportedPipeline == pipeline && asset.ImportedOptionsKey == options.Key &&
                !string.IsNullOrEmpty(asset.PrefabPath) && MatchesDestination(asset.PrefabPath, destination))
            {
                var previous = AssetDatabase.LoadAssetAtPath<GameObject>(asset.PrefabPath);
                if (previous && AddLabels(previous, label, asset.UnmatchedMaterials))
                {
                    unmatchedMaterials = asset.UnmatchedMaterials;
                    return previous;
                }
            }

            if (label == null)
                return null;

            foreach (string path in MatchingPaths(label, destination))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!prefab)
                    continue;
                string unmatched = AssetDatabase.GetLabels(prefab).FirstOrDefault(value => value.StartsWith(UnmatchedPrefix, StringComparison.Ordinal));
                if (unmatched != null && int.TryParse(unmatched.Substring(UnmatchedPrefix.Length), out int count))
                    unmatchedMaterials = Math.Max(0, count);
                SetHistory(asset, path, pipeline, options, unmatchedMaterials);
                return prefab;
            }
            return null;
        }

        // Browsing a grid must never write labels or change the preferred destination.
        public static string Lookup(Guid listing, string pipeline, FabImportOptions options) =>
            MatchingPaths(ImportLabel(listing, pipeline, options), null).FirstOrDefault();

        private static IEnumerable<string> MatchingPaths(string label, string destination)
        {
            var paths = AssetDatabase.FindAssets($"t:Prefab l:{label}", new[] { destination ?? "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path) || !MatchesDestination(path, destination))
                    continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab && AssetDatabase.GetLabels(prefab).Contains(label, StringComparer.Ordinal))
                    yield return path;
            }
        }

        public static void Record(FabAsset asset, GameObject prefab, string path, string pipeline, FabImportOptions options,
            int unmatchedMaterials)
        {
            AddLabels(prefab, ImportLabel(asset, pipeline, options), unmatchedMaterials);
            SetHistory(asset, path, pipeline, options, unmatchedMaterials);
        }

        private static void SetHistory(FabAsset asset, string path, string pipeline, FabImportOptions options, int unmatched)
        {
            asset.PrefabPath = path;
            asset.ImportedPipeline = pipeline;
            asset.ImportedOptionsKey = options.Key;
            asset.UnmatchedMaterials = unmatched;
        }

        private static bool AddLabels(GameObject prefab, string label, int unmatched)
        {
            if (label == null)
                return true;
            string[] labels = AssetDatabase.GetLabels(prefab);
            if (labels.Contains(label, StringComparer.Ordinal))
                return true;
            if (labels.Any(value => value.StartsWith(ListingPrefix, StringComparison.Ordinal)))
                return false;

            // The labels live with the prefab, so restarting or moving the asset preserves the lookup.
            var updated = labels.Append(label);
            if (unmatched > 0)
                updated = updated.Append(UnmatchedPrefix + unmatched);
            AssetDatabase.SetLabels(prefab, updated.ToArray());
            return true;
        }

        private static string ImportLabel(FabAsset asset, string pipeline, FabImportOptions options) =>
            Guid.TryParse(asset.OnlineListingId, out Guid id)
                ? ImportLabel(id, pipeline, options) : null;

        private static string ImportLabel(Guid id, string pipeline, FabImportOptions options) =>
            $"{ListingPrefix}{id:N}_{pipeline}_{options.TextureSize}_{options.LodKey}";

        private static bool MatchesDestination(string path, string destination)
        {
            if (destination == null)
                return true;
            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            return folder == destination || Path.GetDirectoryName(folder)?.Replace('\\', '/') == destination;
        }
    }
}
