using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnityFab.Bridge
{
    internal sealed class FabCatalogEntry
    {
        public FabAsset Asset;
        public long ModelWritten;
        public long ModelLength;

        public bool SameFile(FabCatalogEntry other) =>
            ModelWritten == other.ModelWritten && ModelLength == other.ModelLength;

        public bool SameMetadata(FabCatalogEntry other) =>
            Asset.Title == other.Asset.Title && Asset.Category == other.Asset.Category && Asset.Tags.SequenceEqual(other.Asset.Tags);
    }

    internal static class FabCatalog
    {
        public const string DefaultCategory = "3D Model";
        private const int MaxSidecarSize = 2 * 1024 * 1024;
        private static readonly char[] FileSeparators = { '_', '-', '.', ' ' };

        public static readonly EnumerationOptions LocalFiles = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        public static List<FabCatalogEntry> ReadFolder(string directory, IReadOnlyList<string> models, string relativeDirectory)
        {
            var sidecars = Directory.EnumerateFiles(directory, "*.json", LocalFiles)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(ReadSidecar).Where(sidecar => sidecar.Json != null).ToArray();
            string[] folders = (relativeDirectory ?? "").Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(folder => folder != ".").ToArray();
            var result = new List<FabCatalogEntry>(models.Count);
            foreach (string path in models)
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length == 0)
                    continue;

                string stem = Path.GetFileNameWithoutExtension(path);
                var sidecar = sidecars.FirstOrDefault(item => string.Equals(item.Stem, stem, StringComparison.OrdinalIgnoreCase));
                if (sidecar.Json == null)
                {
                    string[] parts = stem.Split(FileSeparators, StringSplitOptions.RemoveEmptyEntries);
                    sidecar = sidecars.FirstOrDefault(item => item.Id != null &&
                        parts.Contains(item.Id, StringComparer.OrdinalIgnoreCase));
                }

                JObject data = sidecar.Json;
                var semantic = data?["semanticTags"] as JObject;
                string category = Value(data?["category"]) ?? Values(data?["categories"]).LastOrDefault(value => !IsGeneric(value));
                category ??= folders.FirstOrDefault() ?? Value(semantic?["asset_type"]);
                var asset = new FabAsset
                {
                    ModelPath = path,
                    Title = Value(data?["name"]) ?? Value(semantic?["name"]) ?? stem,
                    Category = FormatCategory(category),
                    Tags = NormalizeTags(Values(data?["tags"]).Concat(Values(semantic?["contains"])).Concat(folders)),
                    Materials = null
                };
                result.Add(new FabCatalogEntry { Asset = asset, ModelWritten = file.LastWriteTimeUtc.Ticks, ModelLength = file.Length });
            }
            return result;
        }

        public static void AddLauncherMetadata(FabAsset asset, JObject listing, JObject megascans)
        {
            var category = listing?["category"] as JObject;
            string kind = Value(category?["displayName"]) ?? Value(category?["name"])
                ?? Values(megascans?["categories"]).LastOrDefault(value => !IsGeneric(value))
                ?? Value((megascans?["semanticTags"] as JObject)?["asset_type"]);
            asset.Category = FormatCategory(kind);
            asset.Tags = NormalizeTags(Values(listing?["tags"]).Concat(Values(megascans?["tags"])));
        }

        public static bool Matches(FabAsset asset, string[] words, string category, string tag)
        {
            if (category != null && !string.Equals(asset.Category, category, StringComparison.OrdinalIgnoreCase))
                return false;
            if (tag != null && !asset.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                return false;

            string text = string.Join(" ", asset.Title, Path.GetFileName(asset.ModelPath), asset.Category, string.Join(" ", asset.Tags));
            return words.All(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static string FabSearchUrl(string query)
        {
            const string url = "https://www.fab.com/search";
            return string.IsNullOrWhiteSpace(query) ? url : url + "?q=" + Uri.EscapeDataString(query.Trim());
        }

        private static (string Stem, string Id, JObject Json) ReadSidecar(string path)
        {
            try
            {
                if (new FileInfo(path).Length > MaxSidecarSize)
                    return default;
                using var stream = new StreamReader(path);
                using var reader = new JsonTextReader(stream) { MaxDepth = 32 };
                var data = JObject.Load(reader);
                return (Path.GetFileNameWithoutExtension(path), Value(data["id"]), data);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                // An unrelated or partially written sidecar should not hide the FBX.
                return default;
            }
        }

        private static string Value(JToken value) =>
            value?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)value) ? ((string)value).Trim() : null;

        private static IEnumerable<string> Values(JToken value)
        {
            if (value is JArray array)
            {
                foreach (JToken element in array)
                {
                    string item = Value(element) ?? Value((element as JObject)?["name"]);
                    if (item != null)
                        yield return item;
                }
            }
        }

        private static List<string> NormalizeTags(IEnumerable<string> tags) =>
            tags.Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase).ToList();

        private static bool IsGeneric(string value) =>
            FabFiles.Key(value) is "3d" or "3dasset" or "3dmodel" or "3dmodels";

        private static string FormatCategory(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || IsGeneric(value))
                return DefaultCategory;
            string label = value.Replace('_', ' ').Replace('-', ' ').Trim();
            return label.Length == 0 ? DefaultCategory : char.ToUpperInvariant(label[0]) + label.Substring(1);
        }
    }
}
