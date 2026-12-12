using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnityFab.Bridge
{
    internal sealed class FabTextures
    {
        private readonly string folder;
        private readonly int textureLimit;
        private readonly Dictionary<(string, bool, bool, bool, bool), Texture2D> textures =
            new Dictionary<(string, bool, bool, bool, bool), Texture2D>();
        private readonly List<TextureImporter> temporaryReadable = new List<TextureImporter>();

        public FabTextures(string folder, int textureLimit)
        {
            this.folder = folder;
            this.textureLimit = textureLimit;
        }

        public Texture2D Load(FabMap map, bool srgb = false, bool readable = false)
        {
            if (map == null)
                return null;
            bool normal = map.Kind == FabMapKind.Normal;
            var key = (map.Path, srgb, readable, normal, normal && map.FlipNormalGreen);
            if (textures.TryGetValue(key, out Texture2D existing))
                return existing;
            if (!File.Exists(map.Path))
                throw new IOException($"Texture file is missing: {Path.GetFileName(map.Path)}");

            string filename = FabImporter.SafeName(Path.GetFileNameWithoutExtension(map.Path));
            string destination = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{filename}{Path.GetExtension(map.Path)}");
            File.Copy(map.Path, FabImporter.Absolute(destination));
            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);

            var importer = AssetImporter.GetAtPath(destination) as TextureImporter
                ?? throw new IOException($"Unity cannot import {Path.GetFileName(map.Path)} as a texture.");
            if (normal)
            {
#if UNITY_2022_2_OR_NEWER
                importer.textureType = TextureImporterType.NormalMap;
                importer.flipGreenChannel = map.FlipNormalGreen;
#else
                if (map.FlipNormalGreen)
                {
                    // Older importers cannot invert Y. Bake it into a new project-local PNG.
                    importer.textureType = TextureImporterType.Default;
                    importer.sRGBTexture = false;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.maxTextureSize = textureLimit;
                    importer.isReadable = true;
                    importer.SaveAndReimport();
                    var source = AssetDatabase.LoadAssetAtPath<Texture2D>(destination);
                    var pixels = source.GetPixels32();
                    FlipGreen(pixels);
                    var converted = SavePacked(filename + "_UnityNormal",
                        new Vector2Int(source.width, source.height), pixels, false, true);
                    if (!converted)
                        throw new IOException($"Could not convert normal map {filename}.");
                    AssetDatabase.DeleteAsset(destination);
                    textures.Add(key, converted);
                    return converted;
                }
                importer.textureType = TextureImporterType.NormalMap;
#endif
            }
            importer.sRGBTexture = srgb;
            importer.maxTextureSize = textureLimit;
            if (readable)
            {
                importer.isReadable = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                temporaryReadable.Add(importer);
            }
            importer.SaveAndReimport();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(destination);
            if (!texture)
                throw new IOException($"Unity could not read {Path.GetFileName(map.Path)}.");
            textures.Add(key, texture);
            return texture;
        }

        public Texture2D PackMask(FabMaterialSource source, string name, bool hdrp)
        {
            FabMap metallic = source?.Get(FabMapKind.Metallic);
            FabMap occlusion = source?.Get(FabMapKind.Occlusion);
            FabMap roughness = source?.Get(FabMapKind.Roughness);
            FabMap smoothness = roughness == null ? source?.Get(FabMapKind.Smoothness) : null;
            if (metallic == null && occlusion == null && smoothness == null && roughness == null)
                return null;

            var pixelsByTexture = new Dictionary<Texture2D, Color32[]>();
            var metal = Read(metallic, pixelsByTexture);
            var ao = Read(occlusion, pixelsByTexture);
            var roughOrSmooth = Read(roughness ?? smoothness, pixelsByTexture);
            var size = PackedSize(metal, ao, roughOrSmooth);
            var pixels = new Color32[size.x * size.y];
            for (int y = 0; y < size.y; y++)
            {
                for (int x = 0; x < size.x; x++)
                {
                    byte gloss = roughOrSmooth.Sample(x, y, size, 128);
                    if (roughness != null)
                        gloss = (byte)(255 - gloss);
                    pixels[y * size.x + x] = new Color32(metal.Sample(x, y, size, 0), ao.Sample(x, y, size, 255),
                        hdrp ? (byte)255 : (byte)0, gloss);
                }
            }
            return SavePacked($"{name}_{(hdrp ? "MaskMap" : "MetallicAO")}", size, pixels, false);
        }

        public Texture2D PackOpacity(FabMap colorMap, FabMap opacityMap, string name)
        {
            var pixelsByTexture = new Dictionary<Texture2D, Color32[]>();
            var color = Read(colorMap, pixelsByTexture, true);
            var alpha = Read(opacityMap, pixelsByTexture);
            var size = PackedSize(color, alpha, default);
            var pixels = new Color32[size.x * size.y];
            for (int y = 0; y < size.y; y++)
            {
                for (int x = 0; x < size.x; x++)
                {
                    var pixel = color.Pixel(x, y, size);
                    pixel.a = alpha.Sample(x, y, size, 255);
                    pixels[y * size.x + x] = pixel;
                }
            }
            return SavePacked($"{name}_BaseColorOpacity", size, pixels, true);
        }

        public void ReleaseReadableSources()
        {
            foreach (TextureImporter importer in temporaryReadable)
            {
                importer.isReadable = false;
                importer.SaveAndReimport();
            }
            temporaryReadable.Clear();
        }

        private PixelMap Read(FabMap map, Dictionary<Texture2D, Color32[]> pixelsByTexture, bool srgb = false)
        {
            Texture2D texture = Load(map, srgb, true);
            if (!texture)
                return default;
            if (!pixelsByTexture.TryGetValue(texture, out Color32[] pixels))
            {
                pixels = texture.GetPixels32();
                pixelsByTexture.Add(texture, pixels);
            }
            return new PixelMap(pixels, texture.width, texture.height, map.Channel);
        }

        private Vector2Int PackedSize(PixelMap a, PixelMap b, PixelMap c)
        {
            int width = Mathf.Clamp(Math.Max(a.Width, Math.Max(b.Width, c.Width)), 1, textureLimit);
            int height = Mathf.Clamp(Math.Max(a.Height, Math.Max(b.Height, c.Height)), 1, textureLimit);
            return new Vector2Int(width, height);
        }

        internal static void FlipGreen(Color32[] pixels)
        {
            for (int i = 0; i < pixels.Length; i++)
                pixels[i].g = (byte)(255 - pixels[i].g);
        }

        private Texture2D SavePacked(string name, Vector2Int size, Color32[] pixels, bool srgb, bool normal = false)
        {
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.png");
            var image = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, !srgb);
            try
            {
                image.SetPixels32(pixels);
                image.Apply();
                File.WriteAllBytes(FabImporter.Absolute(path), image.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(image); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (normal)
                importer.textureType = TextureImporterType.NormalMap;
            importer.sRGBTexture = srgb;
            importer.alphaIsTransparency = srgb;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.maxTextureSize = textureLimit;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private readonly struct PixelMap
        {
            private readonly Color32[] pixels;
            private readonly FabChannel channel;
            public readonly int Width;
            public readonly int Height;

            public PixelMap(Color32[] pixels, int width, int height, FabChannel channel)
            {
                this.pixels = pixels;
                Width = width;
                Height = height;
                this.channel = channel;
            }

            public Color32 Pixel(int x, int y, Vector2Int size)
            {
                if (pixels == null)
                    return new Color32(255, 255, 255, 255);
                int column = Math.Min((2 * x + 1) * Width / (2 * size.x), Width - 1);
                int row = Math.Min((2 * y + 1) * Height / (2 * size.y), Height - 1);
                return pixels[row * Width + column];
            }

            public byte Sample(int x, int y, Vector2Int size, byte fallback)
            {
                if (pixels == null)
                    return fallback;
                Color32 pixel = Pixel(x, y, size);
                return channel switch
                {
                    FabChannel.Green => pixel.g,
                    FabChannel.Blue => pixel.b,
                    FabChannel.Alpha => pixel.a,
                    _ => pixel.r
                };
            }
        }
    }
}
