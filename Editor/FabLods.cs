using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace UnityFab.Bridge
{
    internal static class FabLods
    {
        internal sealed class UnavailableException : InvalidOperationException
        {
            public UnavailableException(string message) : base(message) { }
        }

        private static readonly Regex LodName = new Regex(@"^(.*?)[_ .-]lod(\d+)$", RegexOptions.IgnoreCase);
        private static readonly Regex MeshLodName = new Regex(@"(?:^|[_ .-])lod(\d+)(?=$|[_ .-])", RegexOptions.IgnoreCase);

        public static int IndexOf(string path, int fallback)
        {
            Match match = LodName.Match(Path.GetFileNameWithoutExtension(path) ?? "");
            return match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                out int index) ? index : fallback;
        }

        public static string UnityFileStem(string path)
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            Match match = LodName.Match(stem);
            // A separate FBX is assigned its level below. Let Unity import it as a standalone mesh.
            return match.Success ? $"{match.Groups[1].Value}_Level{match.Groups[2].Value}" : stem;
        }

        public static SortedDictionary<int, string> FindSources(FabAsset asset)
        {
            var sources = new SortedDictionary<int, string>();
            string primary = asset.ModelPath;
            sources[IndexOf(primary, 0)] = primary;
            if (asset.Lods != null)
            {
                foreach (FabLodSource lod in asset.Lods)
                {
                    if (lod.Index >= 0 && FabFiles.IsFbx(lod.Path))
                        sources[lod.Index] = lod.Path;
                }
            }

            string stem = Path.GetFileNameWithoutExtension(primary);
            Match namedLod = LodName.Match(stem);
            string family = namedLod.Success ? namedLod.Groups[1].Value : stem;
            string directory = Path.GetDirectoryName(primary);
            foreach (string file in Directory.EnumerateFiles(directory, "*.fbx", FabCatalog.LocalFiles))
            {
                Match sibling = LodName.Match(Path.GetFileNameWithoutExtension(file));
                int index = IndexOf(file, -1);
                if (index >= 0 && string.Equals(family, sibling.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                    sources.TryAdd(index, file);
            }
            return sources;
        }

        public static string Describe(FabAsset asset, GameObject source)
        {
            if (asset.TierSources != null)
                return "  ·  " + string.Join(" / ", asset.TierSources.Keys.Select(i => $"LOD{i} {FabTiers.Sources[i]}"));
            try
            {
                if (!File.Exists(asset.ModelPath))
                    return "";
                var files = FindSources(asset);
                var available = new SortedSet<int>();
                if (files.Count > 1)
                    available.UnionWith(files.Keys);
                else if (source)
                {
                    foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
                    {
                        var levels = group.GetLODs();
                        for (int i = 0; i < levels.Length; i++)
                            if (HasRenderers(levels[i]))
                                available.Add(SourceIndex(group, levels[i], i));
                    }
                    if (available.Count == 0)
                        available.UnionWith(NamedLevels(source).Select(level => level.Key));
                    if (available.Count == 0)
                        available.Add(files.First().Key);
                }
                if (available.Count == 0)
                    return "";
                string range = available.Count > 1 && available.Max - available.Min + 1 == available.Count
                    ? $"{available.Min}–{available.Max}" : string.Join(", ", available);
                return $"  ·  LOD {range}";
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        internal static bool HasNativeLevels(GameObject model) =>
            model.GetComponentsInChildren<LODGroup>(true).Any(group =>
                group.GetLODs().Select((level, slot) => HasRenderers(level) && SourceIndex(group, level, slot) > 0).Any(x => x)) ||
            NamedLevels(model).Any(level => level.Key > 0);

        public static GameObject Instantiate(FabAsset asset, string directory, Scene scene, FabImportOptions options,
            Dictionary<Renderer, FabAsset> sourcesByRenderer)
        {
            if (asset.TierSources != null)
            {
                var levelsByTier = new List<Renderer[]>();
                var container = new GameObject(asset.Title);
                SceneManager.MoveGameObjectToScene(container, scene);
                foreach (var pair in asset.TierSources)
                {
                    var part = InstantiateFile(pair.Value.ModelPath, directory, scene);
                    ApplyEmbedded(part, FabImportOptions.HighestDetail, 0);
                    part.name = $"LOD{pair.Key}_{FabTiers.Sources[pair.Key]}";
                    part.transform.SetParent(container.transform, true);
                    var meshes = part.GetComponentsInChildren<Renderer>(true);
                    if (meshes.Length == 0)
                        throw new InvalidOperationException($"{part.name} has no renderable mesh.");
                    foreach (var renderer in meshes)
                        sourcesByRenderer[renderer] = pair.Value;
                    levelsByTier.Add(meshes);
                }
                if (options.UsesRange || levelsByTier.Count > 1)
                    SetGroupLevels(container.AddComponent<LODGroup>(), levelsByTier);
                return container;
            }
            var sources = FindSources(asset);
            if (sources.Count == 1)
            {
                var source = sources.First();
                GameObject instance = InstantiateFile(source.Value, directory, scene);
                if (options.UsesRange)
                    ApplyRange(instance, options, source.Key);
                else
                    ApplyEmbedded(instance, options.Lod, source.Key);
                return instance;
            }

            if (options.Lod != FabImportOptions.KeepLods && !options.UsesRange)
            {
                int level = options.Lod == FabImportOptions.HighestDetail ? sources.First().Key : options.Lod;
                if (!sources.TryGetValue(level, out string path))
                    throw Missing(level, sources.Keys);
                GameObject instance = InstantiateFile(path, directory, scene);
                ApplyEmbedded(instance, FabImportOptions.HighestDetail, level);
                return instance;
            }

            GameObject root = null;
            var levels = new List<Renderer[]>();
            var chosen = options.UsesRange ? sources.Where(source => options.IncludesLod(source.Key)) : sources;
            foreach (var source in chosen.Take(FabImportOptions.MaxLodCount))
            {
                GameObject part = InstantiateFile(source.Value, directory, scene);
                ApplyEmbedded(part, FabImportOptions.HighestDetail, source.Key);
                var renderers = part.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                    throw new InvalidOperationException($"{Path.GetFileName(source.Value)} has no renderable LOD mesh.");
                if (root)
                {
                    part.transform.SetParent(root.transform, true);
                    part.name = $"LOD{source.Key}";
                }
                else
                    root = part;
                levels.Add(renderers);
            }
            if (!root)
                throw MissingRange(options, sources.Keys);
            SetGroupLevels(root.AddComponent<LODGroup>(), levels);
            return root;
        }

        private static GameObject InstantiateFile(string path, string directory, Scene scene)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(FabImporter.CopyModel(path, directory), scene);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            return instance;
        }

        private static void ApplyEmbedded(GameObject root, int selection, int sourceIndex)
        {
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            if (groups.Length == 0)
            {
                ApplyNamedMeshes(root, selection, sourceIndex);
                return;
            }
            if (selection == FabImportOptions.KeepLods)
                return;

            var discard = new HashSet<Renderer>();
            var keep = new HashSet<Renderer>();
            foreach (LODGroup group in groups)
            {
                LOD[] levels = group.GetLODs();
                if (levels.Length > 0)
                {
                    var slots = Enumerable.Range(0, levels.Length).Where(i => HasRenderers(levels[i])).ToArray();
                    var available = slots.Select(i => SourceIndex(group, levels[i], i)).Distinct().OrderBy(i => i).ToArray();
                    int index = selection == FabImportOptions.HighestDetail ? available.FirstOrDefault() : selection;
                    if (!available.Contains(index))
                        throw Missing(index, available);
                    foreach (int slot in slots.Where(i => SourceIndex(group, levels[i], i) == index))
                        keep.UnionWith(levels[slot].renderers);
                    foreach (LOD level in levels)
                    {
                        if (level.renderers != null)
                            discard.UnionWith(level.renderers);
                    }
                }
                Object.DestroyImmediate(group);
            }
            discard.ExceptWith(keep);
            RemoveRenderers(discard);
        }

        private static void ApplyNamedMeshes(GameObject root, int selection, int sourceIndex)
        {
            var named = NamedLevels(root);
            if (named.Length == 0)
            {
                if (selection >= 0 && selection != sourceIndex)
                    throw Missing(selection, new[] { sourceIndex });
                return;
            }
            if (selection == FabImportOptions.KeepLods)
            {
                if (named.Length > 1)
                {
                    SetGroupLevels(root.AddComponent<LODGroup>(), named.Take(FabImportOptions.MaxLodCount)
                        .Select(level => level.ToArray()).ToArray());
                    RemoveRenderers(named.Skip(FabImportOptions.MaxLodCount).SelectMany(level => level));
                }
                return;
            }
            int index = selection == FabImportOptions.HighestDetail ? named[0].Key : selection;
            if (!named.Any(level => level.Key == index))
                throw Missing(index, named.Select(level => level.Key));
            RemoveRenderers(named.Where(level => level.Key != index).SelectMany(level => level));
        }

        private static IGrouping<int, Renderer>[] NamedLevels(GameObject root) => root.GetComponentsInChildren<Renderer>(true)
            .Select(renderer => (Renderer: renderer, Index: FindMeshLevel(renderer.transform, root.transform)))
            .Where(mesh => mesh.Index >= 0).GroupBy(mesh => mesh.Index, mesh => mesh.Renderer).OrderBy(level => level.Key).ToArray();

        private static void ApplyRange(GameObject root, FabImportOptions options, int sourceIndex)
        {
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            if (groups.Length == 0)
            {
                var named = NamedLevels(root);
                var selected = named.Where(level => options.IncludesLod(level.Key)).Select(level => level.ToArray()).ToArray();
                if (named.Length == 0 && options.IncludesLod(sourceIndex))
                    selected = new[] { root.GetComponentsInChildren<Renderer>(true) };
                if (selected.Length == 0)
                    throw MissingRange(options, named.Length == 0 ? new[] { sourceIndex } : named.Select(level => level.Key));
                RemoveRenderers(named.Where(level => !options.IncludesLod(level.Key)).SelectMany(level => level));
                SetGroupLevels(root.AddComponent<LODGroup>(), selected);
                return;
            }

            var available = new SortedSet<int>();
            var discard = new HashSet<Renderer>();
            var keep = new HashSet<Renderer>();
            var retainedGroups = new List<LODGroup>();
            foreach (LODGroup group in groups)
            {
                var selected = new SortedDictionary<int, List<Renderer>>();
                LOD[] levels = group.GetLODs();
                for (int slot = 0; slot < levels.Length; slot++)
                {
                    if (!HasRenderers(levels[slot]))
                        continue;
                    Renderer[] renderers = levels[slot].renderers.Where(renderer => renderer).ToArray();
                    int index = SourceIndex(group, levels[slot], slot);
                    available.Add(index);
                    discard.UnionWith(renderers);
                    if (!options.IncludesLod(index))
                        continue;
                    if (!selected.TryGetValue(index, out var meshes))
                        selected[index] = meshes = new List<Renderer>();
                    meshes.AddRange(renderers);
                    keep.UnionWith(renderers);
                }
                if (selected.Count == 0)
                    Object.DestroyImmediate(group);
                else
                {
                    SetGroupLevels(group, selected.Values.Select(meshes => meshes.Distinct().ToArray()).ToArray());
                    retainedGroups.Add(group);
                }
            }
            if (keep.Count == 0)
                throw MissingRange(options, available);
            discard.ExceptWith(keep);
            RemoveRenderers(discard);
            foreach (LODGroup group in retainedGroups)
                group.RecalculateBounds();
        }

        private static int SourceIndex(LODGroup group, LOD level, int slot)
        {
            int[] names = level.renderers.Where(renderer => renderer)
                .Select(renderer => FindMeshLevel(renderer.transform, group.transform))
                .Where(index => index >= 0).Distinct().ToArray();
            return names.Length == 1 ? names[0] : slot;
        }

        private static int FindMeshLevel(Transform node, Transform root)
        {
            for (Transform current = node; current != null && current != root; current = current.parent)
            {
                Match match = MeshLodName.Match(current.name);
                if (match.Success && int.TryParse(match.Groups[1].Value, out int index))
                    return index;
            }
            return -1;
        }

        private static void SetGroupLevels(LODGroup group, IList<Renderer[]> meshes)
        {
            var levels = new LOD[meshes.Count];
            for (int i = 0; i < meshes.Count; i++)
                levels[i] = new LOD(i == meshes.Count - 1 ? 0 : Mathf.Pow(.5f, i + 1), meshes[i]);
            group.SetLODs(levels);
            group.RecalculateBounds();
        }

        private static void RemoveRenderers(IEnumerable<Renderer> renderers)
        {
            foreach (Renderer renderer in renderers)
            {
                if (!renderer)
                    continue;
                var filter = renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>() : null;
                Object.DestroyImmediate(renderer);
                if (filter)
                    Object.DestroyImmediate(filter);
            }
        }

        private static bool HasRenderers(LOD level) => level.renderers?.Any(renderer => renderer) == true;

        private static InvalidOperationException Missing(int level, IEnumerable<int> available) =>
            new UnavailableException($"No LOD{level}. Available: {string.Join(", ", available.Select(i => $"LOD{i}"))}. Select another LOD or use the source LODs.");

        private static InvalidOperationException MissingRange(FabImportOptions options, IEnumerable<int> available) =>
            new UnavailableException($"No source meshes in LOD{options.FirstLod}–LOD{options.LastLod}. Available: {string.Join(", ", available.Select(i => $"LOD{i}"))}.");
    }
}
