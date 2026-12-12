using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace UnityFab.Bridge
{
    internal static class FabTiers
    {
        public const string Mapping = "0 Raw  ·  1 High  ·  2 Medium  ·  3 Low";
        public static readonly FabSource[] Sources = { FabSource.Raw, FabSource.High, FabSource.Medium, FabSource.Low };

        public static IEnumerable<int> Levels(FabImportOptions options)
        {
            for (int i = 0; i < Sources.Length; ++i)
                if (options.UsesRange ? options.IncludesLod(i) : options.Lod < 0 || options.Lod == i)
                    yield return i;
        }

        public static FabSource Primary(FabImportOptions options) => options.Source switch
        {
            FabSource.Auto => FabOnlineClient.QualityForTextureSize(options.TextureSize),
            FabSource.Tiers => Levels(options).Select(i => Sources[i]).FirstOrDefault(),
            _ => options.Source
        };

        public static FabAsset Combine(SortedDictionary<int, FabAsset> sources)
        {
            if (sources.Count == 0)
                throw new FabLods.UnavailableException("No matching Fab tiers. " + Mapping);
            var primary = sources.First().Value;
            return new FabAsset
            {
                Title = primary.Title, Category = primary.Category, Tags = primary.Tags,
                ModelPath = primary.ModelPath, OnlineListingId = primary.OnlineListingId,
                Materials = primary.Materials, TierSources = sources
            };
        }

        // Prefer genuine FBX levels. Do not deduce the absence of embedded levels from the filename alone.
        public static bool HasNativeLevels(FabAsset asset)
        {
            var sources = FabLods.FindSources(asset);
            if (sources.Count > 1 || sources.First().Key != 0)
                return true;
            var folder = FabImporter.MakeUniqueFolder("Assets", "__UnityFabInspect");
            try
            {
                var model = FabImporter.CopyModel(asset.ModelPath, folder);
                return FabLods.HasNativeLevels(model);
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        public static FabSource Downloaded(FabAsset asset) =>
            asset.DownloadSource != FabSource.Auto ? asset.DownloadSource : FabOnlineClient.ParseSource(asset.ModelPath);

        public static FabAsset CachedLevels(FabAsset asset, IEnumerable<FabAsset> library, FabImportOptions options)
        {
            var levels = new SortedDictionary<int, FabAsset>();
            foreach (int index in Levels(options))
            {
                var match = library.FirstOrDefault(candidate => candidate.OnlineListingId == asset.OnlineListingId &&
                    Downloaded(candidate) == Sources[index] && File.Exists(candidate.ModelPath));
                if (match == null)
                    throw new FabLods.UnavailableException($"{Sources[index]} is missing from Local Library. Download it via Quixel Online.");
                levels[index] = match;
            }
            if (levels.Count == 0)
                throw new FabLods.UnavailableException("No matching tier in Local Library. Download it in Quixel Online. " + Mapping);
            return Combine(levels);
        }
    }
}
