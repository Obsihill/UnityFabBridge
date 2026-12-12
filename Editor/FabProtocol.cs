using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace UnityFab.Bridge
{
    internal sealed class FabExport
    {
        public string Id;
        public string Path;
        public int CallbackPort;
        public List<FabAsset> Assets = new List<FabAsset>();
    }

    internal static class FabProtocol
    {
        public const string Version = "0.1.0";
        public const int DefaultPort = 31337;
        public const string PingReply = "{'plugin_version': '" + Version + "'}";

        public static IEnumerable<FabExport> Parse(string json)
        {
            JToken root = JToken.Parse(json);
            if (root is JObject wrapper)
                root = wrapper["assets"] as JArray ?? wrapper["items"] as JArray ?? wrapper["data"] as JArray ?? new JArray(wrapper);
            if (root is not JArray entries)
                throw new FormatException("Fab did not send an export object or an array.");

            return entries.OfType<JObject>().Select(ParseExport);
        }

        private static FabExport ParseExport(JObject entry)
        {
            var metadata = entry["metadata"] as JObject;
            string source = Text(entry["path"]);
            var export = new FabExport
            {
                Id = Text(entry["id"]),
                Path = source,
                CallbackPort = Number((metadata?["launcher"] as JObject)?["listening_port"], 0)
            };
            var megascans = metadata?["megascans"] as JObject;
            var listing = (metadata?["fab"] as JObject)?["listing"] as JObject;
            string name = Text(megascans?["name"])
                ?? Text(listing?["title"])
                ?? Text(entry["name"]);

            // Keep empty entries so material_index continues to address the original array.
            var materials = new List<FabMaterialSource>();
            if (entry["materials"] is JArray definitions)
            {
                foreach (JToken value in definitions)
                    materials.Add(ReadMaterial(value as JObject, source));
            }

            if (entry["meshes"] is not JArray meshes)
                return export;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JObject mesh in meshes.OfType<JObject>())
            {
                JObject model = mesh;
                string file = LocalFile(Text(mesh["file"]), source);
                var lods = (mesh["lods"] as JArray)?.OfType<JObject>()
                    .Select((lod, index) =>
                    {
                        string path = LocalFile(Text(lod["file"]), source);
                        int level = Number(lod["level"], Number(lod["lod"], FabLods.IndexOf(path, index)));
                        return (Payload: lod, Source: new FabLodSource { Path = path, Index = level });
                    }).Where(lod => FabFiles.IsFbx(lod.Source.Path)).OrderBy(lod => lod.Source.Index).ToList();
                if (!FabFiles.IsFbx(file) && lods?.Count > 0)
                {
                    model = lods[0].Payload;
                    file = lods[0].Source.Path;
                }
                if (!FabFiles.IsFbx(file) || !seen.Add(file))
                    continue;

                var additional = (entry["additional_textures"] as JArray)?.Select(path => LocalFile(Text(path), source))
                    .Where(path => path != null);
                var textureSets = materials.Any(material => material.Maps.Count > 0)
                    ? materials
                    : FabFiles.FindMaterials(file, additional);
                string modelName = Text(mesh["name"]) ?? System.IO.Path.GetFileNameWithoutExtension(file);
                var asset = new FabAsset
                {
                    Title = name == null || meshes.Count > 1 ? modelName : name,
                    ModelPath = file,
                    Lods = lods?.Select(lod => lod.Source).ToList(),
                    Materials = textureSets,
                    PreferredMaterial = ReferenceEquals(textureSets, materials)
                        ? Number(model?["material_index"], Number(mesh["material_index"], -1)) : -1
                };
                FabCatalog.AddLauncherMetadata(asset, listing, megascans);
                export.Assets.Add(asset);
            }
            return export;
        }

        private static FabMaterialSource ReadMaterial(JObject definition, string root)
        {
            var result = new FabMaterialSource { Name = Text(definition?["name"]) };
            if (definition?["textures"] is not JObject textures)
                return result;

            // Prefer explicit maps to shared ORM channels when both are supplied.
            foreach (var texture in textures.Properties().OrderBy(map => FabFiles.Key(map.Name) is "orm" or "aoroughmetal"))
            {
                string path = LocalFile(Text(texture.Value) ?? Text((texture.Value as JObject)?["path"]), root);
                if (path == null)
                    continue;
                bool flip = definition["flipnmapgreenchannel"]?.Type == JTokenType.Boolean
                    ? definition["flipnmapgreenchannel"].Value<bool>()
                    : FabFiles.UsesDirectXNormals(path);
                FabFiles.AddMaps(result, texture.Name, path, flip);
            }
            return result;
        }

        private static string LocalFile(string file, string root)
        {
            if (string.IsNullOrWhiteSpace(file))
                return null;
            if (!System.IO.Path.IsPathFullyQualified(file))
            {
                if (string.IsNullOrWhiteSpace(root) || !System.IO.Path.IsPathFullyQualified(root))
                    return null;
                file = System.IO.Path.Combine(root, file);
            }
            return file.StartsWith(@"\\", StringComparison.Ordinal) || file.StartsWith("//", StringComparison.Ordinal)
                ? null
                : System.IO.Path.GetFullPath(file);
        }

        private static string Text(JToken value) =>
            value?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)value) ? (string)value : null;

        private static int Number(JToken value, int fallback) =>
            value is JValue scalar && int.TryParse(scalar.ToString(), out int number) ? number : fallback;
    }
}
