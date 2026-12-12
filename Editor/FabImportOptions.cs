namespace UnityFab.Bridge
{
    // These are Fab download packages. Only the Tiers mode assigns them Unity level numbers.
    internal enum FabSource { Auto, Raw, High, Medium, Low, Tiers }

    internal readonly struct FabImportOptions
    {
        public const int KeepLods = -2;
        public const int LodRange = -3;
        public const int HighestDetail = -1;
        public const int DefaultTextureSize = 1024;
        public const int MaxLodCount = 8;

        public int TextureSize { get; }
        public int Lod { get; }
        public int FirstLod { get; }
        public int LastLod { get; }
        public FabSource Source { get; }
        public bool AutoLevels => Source == FabSource.Auto &&
            (Lod is >= 1 and <= 3 || UsesRange && LastLod > 0 && FirstLod <= 3);
        public bool UsesRange => Lod == LodRange;
        // Preserve 0.2.0 labels for FBX imports. A tier group is always saved with Source = Tiers.
        private string SourceKey => Source == FabSource.Auto ? "" : "_" + Source;
        public string LodKey => (UsesRange ? $"Range_{FirstLod}_{LastLod}" : (Lod + 2).ToString()) + SourceKey;
        public string Key => UsesRange ? $"{TextureSize}:{LodKey}" : $"{TextureSize}:{Lod}{SourceKey}";

        public FabImportOptions(int textureSize, int lod) : this(textureSize, lod, 0, MaxLodCount - 1) { }

        public FabImportOptions(int textureSize, int lod, int firstLod, int lastLod)
            : this(textureSize, lod, firstLod, lastLod, FabSource.Auto) { }

        public FabImportOptions(int textureSize, int lod, int firstLod, int lastLod, FabSource source)
        {
            Source = source >= FabSource.Auto && source <= FabSource.Tiers ? source : FabSource.Auto;
            TextureSize = textureSize is 512 or 1024 or 2048 or 4096 or 8192 ? textureSize : DefaultTextureSize;
            Lod = lod >= LodRange && lod < MaxLodCount ? lod : KeepLods;
            FirstLod = System.Math.Clamp(firstLod, 0, MaxLodCount - 1);
            LastLod = System.Math.Clamp(lastLod, FirstLod, MaxLodCount - 1);
        }

        public FabImportOptions WithSource(FabSource source) =>
            new FabImportOptions(TextureSize, Lod, FirstLod, LastLod, source);

        public static string SourceLabel(FabSource source) => source switch
        {
            FabSource.Auto => "Auto",
            FabSource.Tiers => "Fab LODs",
            _ => source.ToString()
        };

        public bool IncludesLod(int index) => index >= FirstLod && index <= LastLod;

        public static string TextureLabel(int size) => size < 1024 ? size.ToString() : $"{size / 1024}K";

        public static string LodLabel(int lod) => lod switch
        {
            KeepLods => "Use source LODs",
            LodRange => "LOD range",
            HighestDetail => "Off (highest detail)",
            _ => $"LOD{lod} only"
        };
    }
}
