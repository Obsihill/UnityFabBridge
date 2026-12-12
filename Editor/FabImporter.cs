using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UnityFab.Bridge
{
    internal static class FabImporter
    {
        public const string DefaultFolder = "Assets/Fab Imports";

        public static string Pipeline
        {
            get
            {
                RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
                return pipeline?.GetType().Name switch
                {
                    "UniversalRenderPipelineAsset" => "URP",
                    "HDRenderPipelineAsset" => "HDRP",
                    _ => null
                };
            }
        }

        public static GameObject Import(FabAsset asset, string destination, string pipeline, FabImportOptions options,
            out int unmatchedMaterials) =>
            ImportWithProgress(asset, destination, pipeline, options, out unmatchedMaterials, out _, null);

        public static GameObject ImportWithProgress(FabAsset asset, string destination, string pipeline, FabImportOptions options,
            out int unmatchedMaterials, out bool reused, Action<string, float> progress)
        {
            unmatchedMaterials = 0;
            reused = false;
            string shaderName = pipeline switch
            {
                "URP" => "Universal Render Pipeline/Lit",
                "HDRP" => "HDRP/Lit",
                _ => throw new InvalidOperationException("Set an active URP or HDRP pipeline in Project Settings before importing.")
            };

            if (destination != null && !IsAssetFolder(destination))
                throw new IOException("Choose an import folder inside Assets.");

            var previous = FabImportedPrefabs.Find(asset, destination, pipeline, options, out unmatchedMaterials);
            if (previous)
            {
                reused = true;
                return previous;
            }
            if (!FabFiles.IsFbx(asset.ModelPath))
                throw new FileNotFoundException("The exported FBX is missing. Export it from Fab again.");
            asset.EnsureMaterials();

            Shader shader = Shader.Find(shaderName);
            if (!shader)
                throw new InvalidOperationException($"The {pipeline} Lit shader is unavailable. Check the project's render pipeline.");

            destination ??= EnsureDefaultFolder();

            string title = SafeName(asset.Title);
            string folder = MakeUniqueFolder(destination, title);
            UnityEngine.SceneManagement.Scene previewScene = default;
            bool complete = false;
            try
            {
                progress?.Invoke("Importing FBX", .1f);
                previewScene = EditorSceneManager.NewPreviewScene();
                var sourcesByRenderer = new Dictionary<Renderer, FabAsset>();
                var instance = FabLods.Instantiate(asset, folder, previewScene, options, sourcesByRenderer);
                instance.name = title;
                var renderers = instance.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer).ToArray();
                if (renderers.Length == 0)
                    throw new InvalidOperationException("The FBX does not contain a renderable mesh.");

                progress?.Invoke("Converting Lit materials", .45f);
                string texturesFolder = MakeUniqueFolder(folder, "Textures");
                var textures = new FabTextures(texturesFolder, options.TextureSize);
                // Different Fab tiers can use different UV layouts and material slots.
                foreach (var group in renderers.GroupBy(r => sourcesByRenderer.TryGetValue(r, out var owner) ? owner : asset))
                    unmatchedMaterials += ApplyMaterials(group.ToArray(), group.Key, shader, textures, folder, pipeline, instance);
                textures.ReleaseReadableSources();

                progress?.Invoke("Saving prefab", .9f);
                string prefabPath = $"{folder}/{title}.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                if (!prefab)
                    throw new IOException("Unity could not save the prefab.");
                FabImportedPrefabs.Record(asset, prefab, prefabPath, pipeline, options, unmatchedMaterials);
                AssetDatabase.SaveAssets();
                complete = true;
                return prefab;
            }
            finally
            {
                if (previewScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(previewScene);
                if (!complete)
                    AssetDatabase.DeleteAsset(folder);
            }
        }

        private static int ApplyMaterials(Renderer[] renderers, FabAsset asset, Shader shader, FabTextures textures,
            string folder, string pipeline, GameObject instance)
        {
            asset.EnsureMaterials();
            int unmatchedMaterials = 0;
            string title = asset.Title;
            var bindings = renderers.Select(renderer => (Renderer: renderer, Slots: GetSlots(renderer))).ToArray();
            var originalMaterials = bindings.SelectMany(binding => binding.Slots).Distinct().ToArray();
            bool singleSlot = HasSingleSlot(originalMaterials);
            if (!singleSlot && instance.TryGetComponent(out LODGroup group) && renderers.Length == instance.GetComponentsInChildren<Renderer>(true).Length)
            {
                var slotsByRenderer = bindings.ToDictionary(binding => binding.Renderer, binding => binding.Slots);
                LOD[] levels = group.GetLODs();
                var grouped = new HashSet<Renderer>(levels.SelectMany(level => level.renderers ?? Array.Empty<Renderer>()));
                singleSlot = bindings.All(binding => grouped.Contains(binding.Renderer)) &&
                    levels.All(level => HasSingleSlot((level.renderers ?? Array.Empty<Renderer>())
                        .Where(renderer => renderer && slotsByRenderer.ContainsKey(renderer))
                        .SelectMany(renderer => slotsByRenderer[renderer])));
            }
            var materials = new Dictionary<Material, Material>();
            Material emptyMaterial = null;
            foreach (Material original in originalMaterials)
            {
                string slotName = original ? original.name : title;
                FabMaterialSource source = asset.MatchMaterial(slotName, singleSlot);
                if (source == null && asset.Materials.Any(material => material.Maps.Count > 0))
                    unmatchedMaterials++;
                Material lit = CreateLit(shader, original, source, textures, folder, slotName, pipeline == "HDRP");
                if (original)
                    materials.Add(original, lit);
                else
                    emptyMaterial = lit;
            }
            foreach (var binding in bindings)
            {
                binding.Renderer.sharedMaterials = Array.ConvertAll(binding.Slots,
                    original => original ? materials[original] : emptyMaterial);
            }
            return unmatchedMaterials;
        }

        public static GameObject CopyModel(string source, string folder)
        {
            string filename = SafeName(FabLods.UnityFileStem(source)) + ".fbx";
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{filename}");
            File.Copy(source, Absolute(path));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!model)
                throw new IOException($"Unity could not open {Path.GetFileName(source)} as an FBX model.");
            return model;
        }

        public static string Absolute(string projectPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", projectPath));

        public static bool IsAssetFolder(string path) => !string.IsNullOrEmpty(path) &&
            (path == "Assets" || path.StartsWith("Assets/", StringComparison.Ordinal)) && AssetDatabase.IsValidFolder(path);

        public static string MakeUniqueFolder(string parent, string name)
        {
            string proposed = AssetDatabase.GenerateUniqueAssetPath($"{parent}/{name}");
            string guid = AssetDatabase.CreateFolder(parent, Path.GetFileName(proposed));
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
                throw new IOException($"Could not create a folder for {name}.");
            return path;
        }

        public static string SafeName(string name)
        {
            string result = new string((name ?? "").Select(character => char.IsLetterOrDigit(character) ||
                character == ' ' || character == '-' || character == '_' ? character : '_').Take(70).ToArray()).Trim();
            return string.IsNullOrEmpty(result) ? "Fab Asset" : result;
        }

        private static string EnsureDefaultFolder() =>
            AssetDatabase.IsValidFolder(DefaultFolder) ? DefaultFolder : MakeUniqueFolder("Assets", "Fab Imports");

        private static Material[] GetSlots(Renderer renderer)
        {
            var materials = renderer.sharedMaterials;
            Mesh mesh = renderer is SkinnedMeshRenderer skinned
                ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh && mesh.subMeshCount > materials.Length)
                Array.Resize(ref materials, mesh.subMeshCount);
            return materials.Length == 0 ? new Material[1] : materials;
        }

        private static bool HasSingleSlot(IEnumerable<Material> materials) =>
            materials.Select(material => material ? FabFiles.Key(material.name) : "").Distinct().Take(2).Count() == 1;

        private static Material CreateLit(Shader shader, Material original, FabMaterialSource maps, FabTextures textures,
            string folder, string slotName, bool hdrp)
        {
            string name = SafeName(slotName);
            var material = new Material(shader) { name = name };
            try
            {
                FabMap baseColor = maps?.Get(FabMapKind.BaseColor);
                FabMap opacity = maps?.Get(FabMapKind.Opacity);
                Texture albedo = opacity != null
                    ? textures.PackOpacity(baseColor, opacity, name)
                    : textures.Load(baseColor, true);
                if (!albedo && original)
                    albedo = original.mainTexture;
                if (albedo)
                    material.SetTexture(hdrp ? "_BaseColorMap" : "_BaseMap", albedo);
                if (baseColor == null && original && original.HasProperty("_Color"))
                    material.SetColor("_BaseColor", original.color);

                var normal = textures.Load(maps?.Get(FabMapKind.Normal));
                if (normal)
                    material.SetTexture(hdrp ? "_NormalMap" : "_BumpMap", normal);
                var mask = textures.PackMask(maps, name, hdrp);
                if (mask && hdrp)
                    material.SetTexture("_MaskMap", mask);
                if (mask && !hdrp)
                {
                    material.SetTexture("_MetallicGlossMap", mask);
                    material.SetTexture("_OcclusionMap", mask);
                    material.SetFloat("_Smoothness", 1);
                    material.SetFloat("_SmoothnessTextureChannel", 0);
                }

                var emission = textures.Load(maps?.Get(FabMapKind.Emission), true);
                if (emission)
                {
                    material.SetTexture(hdrp ? "_EmissiveColorMap" : "_EmissionMap", emission);
                    material.SetColor(hdrp ? "_EmissiveColor" : "_EmissionColor", Color.white);
#if UNITY_7000_0_OR_NEWER
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmission;
#else
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
#endif
                }
                if (opacity != null)
                {
                    material.SetFloat(hdrp ? "_AlphaCutoffEnable" : "_AlphaClip", 1);
                    material.SetFloat(hdrp ? "_AlphaCutoff" : "_Cutoff", 0.5f);
                }

                var materialEditor = (MaterialEditor)Editor.CreateEditor(material, typeof(MaterialEditor));
                try
                {
                    var validator = materialEditor.customShaderGUI
                        ?? throw new InvalidOperationException($"Unity could not initialize the {shader.name} material inspector.");
                    validator.ValidateMaterial(material);
                }
                finally { Object.DestroyImmediate(materialEditor); }

                string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.mat");
                AssetDatabase.CreateAsset(material, path);
                return material;
            }
            catch
            {
                if (!EditorUtility.IsPersistent(material))
                    Object.DestroyImmediate(material);
                throw;
            }
        }
    }
}
