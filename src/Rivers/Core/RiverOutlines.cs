namespace EarthMap.Core
{
    /// <summary>
    /// Copernicus GLO-90 river-water outlines north of 60°S, baked by tools/bake_river_outlines.py. Uses LakeOutlineData's
    /// layout with "EMRO" magic; each piece stores its median GLO-90 water-surface height. TerrainModel draws it on dry
    /// land at the nearest river course's level. Outlines overlap adjoining lakes and sea so their shores meet.
    /// Version 1 excludes HydroLAKES reservoirs. Version 2 uses DamRemovalData's reservoirs and river-width corridors
    /// through dams, and fills bridge gaps without counting bridge decks in water levels.
    /// From version 3, corner contacts join through the lower pixel; wide water is smoothed and narrow pieces flagged.
    /// Overlaps count as one water, and tile edges retain pixel boundaries so neighbours meet. Vertex units per degree:
    /// 2,400 in versions 1–2, 24,000 from version 3. Version 4 uses dam rules 3 with Global Dam Watch reservoirs.
    /// Version 5 uses dam rules 4 and GLO-90's pixel-is-point grid: cell (r, c) is centred on
    /// (lat0 + 1 - r/1200, lon0 + c/cols). Tiles include their south and east neighbours' first row and column before
    /// clipping to the tile square, so outlines align with FineElevation's heights.
    /// </summary>
    public static class RiverOutlineData
    {
        /// <summary>The newest version, which new worlds with the dams taken out record (EarthParams.RiverOutlines).</summary>
        public const int FileVersion = 5;
        static readonly PinnedFile[] Pins = { new(FileName(1), 30_314_258, "52a0c79ebc7925ac086a271a1817b144b472b08f34aa28bd8547b1d549f3807b"),
            new(FileName(2), 30_630_118, "6e10438fa0cdd68f679c2bcc3a443f7d5bdc43b3194cc8627a2ce6a8b820aaf1"),
            new(FileName(3), 35_782_184, "ed4bb2d57db40175a9cc76731136a62321fa85a6d755fb10e7d27e324bd37e28"),
            new(FileName(4), 35_694_389, "83b5da9a9f364d5795fcec05bffed761430aa02c4de00c17a7b3b9081b9e1235"),
            new(FileName(5), 35_947_613, "b83cef11376d21f9eb50f9f5679066d922b1862fca6510c48da8e4d3517ee0c9") };

        /// <summary>A version's file name in the GLO-90 folder and on Earth's data release.</summary>
        public static string FileName(int version) => $"rivers-outline-glo90-{version}.bin";
        /// <summary>An unsupported version's pin is one no file matches (size -1).</summary>
        static PinnedFile Pin(int version) => version is >= 1 and <= FileVersion ? Pins[version - 1] : new(FileName(version), -1, "");

        /// <summary>The outline version matching these dam rules and their baked corridors, for new GLO-90 worlds.</summary>
        public static int VersionForDams(int damRules)
            => damRules >= DamRemovalData.Rules4 ? 5 : damRules >= DamRemovalData.Rules3 ? 4 : damRules >= DamRemovalData.Rules2 ? 3 : damRules >= 1 ? 2 : 1;
        /// <summary>Clamps the saved version to the range this build reads.</summary>
        public static int Usable(int saved) => System.Math.Clamp(saved, 1, FileVersion);

        /// <summary>Expected file size in bytes; -1 for an unsupported version.</summary>
        public static long FileBytes(int version) => Pin(version).Bytes;
        public static string FileSha256(int version) => Pin(version).Sha256;

        /// <summary>Whether these bytes are the file of this version this build was made for (size and SHA-256).</summary>
        public static bool IsExpected(int version, byte[] bytes, out string why) => Pin(version).Matches(bytes, out why);

        /// <summary>A file of any version this build knows (the version is the file's own).</summary>
        public static LakeOutlineData Read(byte[] file)
        {
            int v = file != null && file.Length >= 8 ? System.BitConverter.ToInt32(file, 4) : 0;
            return LakeOutlineData.Read(file, FileName(Usable(v)), "EMRO", v is >= 1 and <= FileVersion ? v : FileVersion);
        }
    }
}
