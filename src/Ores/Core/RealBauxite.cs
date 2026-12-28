using System;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    public sealed class RealBauxite
    {
        /// <summary>The newest bauxite rules: new worlds that choose their bauxite save it.</summary>
        public const int RulesVersion = 1;
        public static string RulesAsset(int version) => "earth:config/bauxite-rules-v" + version + ".json";
        /// <summary>Mixed into the world's noise seed for the bodies' placement, so they draw apart from the ore maps' plan.</summary>
        public const long SeedSalt = 0xba0c17e;

        public readonly int Version;
        /// <summary>The frozen deposit-catalogue version whose bodies are read.</summary>
        public readonly int Catalogue;
        /// <summary>The catalogue's ore code of bauxite: the bodies whose every ore is this code are the world's bauxite.</summary>
        public readonly string Code;

        public RealBauxite(string rulesJson)
        {
            using var doc = JsonDocument.Parse(rulesJson);
            var root = doc.RootElement;
            Version = root.TryGetProperty("version", out var v) && v.TryGetInt32(out int n) ? n : 0;
            if (Version < 1 || Version > RulesVersion) throw new FormatException("bauxite rules version " + Version + " is not one this build reads");
            Catalogue = root.TryGetProperty("catalogue", out var c) && c.TryGetInt32(out int k) ? k : 0;
            if (Catalogue < 1) throw new FormatException("bauxite rules v" + Version + " name no deposit catalogue");
            Code = root.TryGetProperty("code", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            if (string.IsNullOrWhiteSpace(Code)) throw new FormatException("bauxite rules v" + Version + " name no ore code");
        }

        /// <summary>Keeps bodies whose ores all match Code, binds them to slot 0 for the single placed block, clears areas and returns the count.</summary>
        public int KeepBauxite(OreDepositCatalog catalog)
        {
            catalog.Areas.Clear();
            catalog.Deposits.RemoveAll(d => d.Ores == null || d.Ores.Length == 0 || d.Ores.Any(ore => ore.Code != Code));
            foreach (var d in catalog.Deposits) foreach (var ore in d.Ores) ore.Slot = 0;
            return catalog.Deposits.Count;
        }
    }
}
