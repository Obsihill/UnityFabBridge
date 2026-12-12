using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UnityFab.Bridge
{
    internal enum FabMapKind { BaseColor, Normal, Metallic, Roughness, Smoothness, Occlusion, Opacity, Emission }
    internal enum FabChannel { Red, Green, Blue, Alpha }

    [Serializable]
    internal sealed class FabMap
    {
        public FabMapKind Kind;
        public string Path;
        public FabChannel Channel;
        public bool FlipNormalGreen;
    }

    [Serializable]
    internal sealed class FabMaterialSource
    {
        public string Name;
        public List<FabMap> Maps = new List<FabMap>();

        public FabMap Get(FabMapKind kind) => Maps.Find(map => map.Kind == kind);
    }

    [Serializable]
    internal sealed class FabLodSource
    {
        public int Index;
        public string Path;
    }

    [Serializable]
    internal sealed class FabAsset
    {
        private static readonly Regex QuixelPlantVariant = new Regex(
            @"^(?<set>.+[_ .-](?<id>[a-z0-9]+)[_ .-](?:low|mid|medium|high|raw))[_ .-]\k<id>[_ .-]var[a-z0-9]+[_ .-]lod\d+$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex BillboardResolution = new Regex(
            @"[_ .-](?:1|2|4|8|16)k(?=[_ .-]billboard$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public string Title;
        public string ModelPath;
        public string Category = FabCatalog.DefaultCategory;
        public List<string> Tags = new List<string>();
        public List<FabLodSource> Lods;
        public int PreferredMaterial = -1;
        public List<FabMaterialSource> Materials = new List<FabMaterialSource>();
        public string OnlineListingId;
        public FabSource DownloadSource;
        // A temporary import plan. The library keeps the real files as separate entries.
        [NonSerialized] public SortedDictionary<int, FabAsset> TierSources;
        public string PrefabPath;
        public string ImportedPipeline;
        public string ImportedOptionsKey;
        public int UnmatchedMaterials;

        public static FabAsset FromFile(string path)
        {
            if (!FabFiles.IsFbx(path))
                throw new IOException("Choose a local FBX file that exists on disk.");

            string modelPath = Path.GetFullPath(path);
            var entry = FabCatalog.ReadFolder(Path.GetDirectoryName(modelPath), new[] { modelPath }, null).FirstOrDefault();
            if (entry == null)
                throw new IOException("The FBX is empty or is still downloading.");
            var asset = entry.Asset;
            asset.EnsureMaterials();
            return asset;
        }

        public void EnsureMaterials() => Materials ??= FabFiles.FindMaterials(ModelPath);

        public FabMaterialSource MatchMaterial(string slotName, bool singleSlot)
        {
            if (singleSlot && PreferredMaterial >= 0 && PreferredMaterial < Materials.Count &&
                Materials[PreferredMaterial].Maps.Count > 0)
                return Materials[PreferredMaterial];
            string key = FabFiles.Key(slotName);
            var nameMatches = Materials.Where(material => material.Maps.Count > 0 &&
                !string.IsNullOrEmpty(key) && FabFiles.Key(material.Name) == key).Take(2).ToArray();
            if (nameMatches.Length == 1)
                return nameMatches[0];

            // Quixel plant variants share an Atlas, with separate textures for the billboard LOD.
            if (key is "atlas" or "billboard")
            {
                Match variant = QuixelPlantVariant.Match(Path.GetFileNameWithoutExtension(ModelPath) ?? "");
                if (variant.Success)
                {
                    string set = variant.Groups["set"].Value;
                    string setKey = FabFiles.Key(key == "billboard" ? set + "_Billboard" : set);
                    var matches = Materials.Where(material => material.Maps.Count > 0 &&
                        FabFiles.Key(BillboardResolution.Replace(material.Name ?? "", "")) == setKey).Take(2).ToArray();
                    return matches.Length == 1 ? matches[0] : null;
                }
            }

            if (!singleSlot)
                return null;
            var candidates = Materials.Where(material => material.Maps.Count > 0).Take(2).ToArray();
            if (candidates.Length == 1)
                return candidates[0];
            string modelName = Regex.Replace(Path.GetFileNameWithoutExtension(ModelPath), @"[_ .-]lod\d+$", "",
                RegexOptions.IgnoreCase);
            var modelMatches = Materials.Where(material => material.Maps.Count > 0 &&
                FabFiles.Key(material.Name) == FabFiles.Key(modelName)).Take(2).ToArray();
            return modelMatches.Length == 1 ? modelMatches[0] : null;
        }
    }

    internal static class FabFiles
    {
        private static readonly Regex NormalSuffix = new Regex(@"(?:[_ .-](?:opengl|gl|directx|dx))$", RegexOptions.IgnoreCase);
        private static readonly string[] TextureFolders = { "textures", "maps", "images" };
        private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".png", ".jpg", ".jpeg", ".tga", ".tif", ".tiff", ".exr", ".psd", ".bmp" };
        private static readonly (FabMapKind Kind, string[] Names)[] Maps =
        {
            (FabMapKind.BaseColor, new[] { "base_color", "basecolor", "diffuse", "color", "albedo", "col", "alb" }),
            (FabMapKind.Normal, new[] { "normal_map", "normalmap", "normalsgl", "normdx", "normals", "normal", "nmap", "norm", "nor" }),
            (FabMapKind.Metallic, new[] { "metalness", "metallic", "metal" }),
            (FabMapKind.Roughness, new[] { "roughness", "rough", "rou" }),
            (FabMapKind.Smoothness, new[] { "smoothness", "glossiness", "gloss" }),
            (FabMapKind.Occlusion, new[] { "ambient_occlusion", "ambientocclusion", "occlusion", "occ", "ao" }),
            (FabMapKind.Opacity, new[] { "opacity", "alpha", "cutout" }),
            (FabMapKind.Emission, new[] { "emission", "emissive", "emit" })
        };

        public static bool IsFbx(string path) => string.Equals(Path.GetExtension(path), ".fbx",
            StringComparison.OrdinalIgnoreCase) && File.Exists(path);

        public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path)) && File.Exists(path);

        public static string Key(string name) => string.Concat((name ?? "").Where(char.IsLetterOrDigit)).ToLowerInvariant();

        public static bool UsesDirectXNormals(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            return !name.EndsWith("opengl", StringComparison.Ordinal) && !name.EndsWith("gl", StringComparison.Ordinal);
        }

        public static void AddMaps(FabMaterialSource material, string semantic, string path, bool flipNormalGreen)
        {
            if (!IsImage(path))
                return;

            string key = Key(semantic);
            foreach (var entry in Maps)
            {
                if (!entry.Names.Any(name => Key(name) == key))
                    continue;
                AddMap(material, entry.Kind, path, FabChannel.Red, flipNormalGreen);
                return;
            }

            if (key != "orm" && key != "occlusionroughnessmetallic" && key != "aoroughmetal")
                return;
            AddMap(material, FabMapKind.Occlusion, path, FabChannel.Red, false);
            AddMap(material, FabMapKind.Roughness, path, FabChannel.Green, false);
            AddMap(material, FabMapKind.Metallic, path, FabChannel.Blue, false);
        }

        public static List<FabMaterialSource> FindMaterials(string modelPath, IEnumerable<string> additionalPaths = null)
        {
            string directory = Path.GetDirectoryName(modelPath);
            var paths = new List<string>(Directory.EnumerateFiles(directory));
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                if (TextureFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                    paths.AddRange(Directory.EnumerateFiles(child));
            }
            if (additionalPaths != null)
                paths.AddRange(additionalPaths);

            var groups = new Dictionary<string, FabMaterialSource>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in paths.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                if (!IsImage(file))
                    continue;
                if (!SplitTextureName(Path.GetFileNameWithoutExtension(file), out string name, out string semantic))
                    continue;
                if (!groups.TryGetValue(name, out FabMaterialSource group))
                {
                    group = new FabMaterialSource { Name = name };
                    groups.Add(name, group);
                }
                AddMaps(group, semantic, file, UsesDirectXNormals(file));
            }
            return groups.Values.ToList();
        }

        private static bool SplitTextureName(string file, out string name, out string semantic)
        {
            string withoutConvention = NormalSuffix.Replace(file, "");
            var semantics = Maps.SelectMany(entry => entry.Names).Append("orm").OrderByDescending(value => value.Length);
            foreach (string candidate in semantics)
            {
                int suffixStart = withoutConvention.Length - candidate.Length;
                if (suffixStart < 0 || !withoutConvention.EndsWith(candidate, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (suffixStart > 0 && char.IsLetterOrDigit(withoutConvention[suffixStart - 1]))
                    continue;

                name = withoutConvention.Substring(0, suffixStart).TrimEnd(' ', '.', '_', '-');
                name = Regex.Replace(name, @"(?:[_ .-](?:1|2|4|8|16)k)$", "", RegexOptions.IgnoreCase);
                semantic = candidate;
                return true;
            }
            name = semantic = null;
            return false;
        }

        private static void AddMap(FabMaterialSource material, FabMapKind kind, string path, FabChannel channel, bool flip)
        {
            if (material.Get(kind) == null)
                material.Maps.Add(new FabMap { Kind = kind, Path = path, Channel = channel, FlipNormalGreen = flip });
        }
    }
}
