using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Mapped soil fertility, humus depth and peat.</summary>
    public sealed class GroundSoils
    {
        /// <summary>Natural fertility classes the rules name, poorest first.</summary>
        public static readonly string[] Fertility = { "verylow", "low", "medium", "high" };
        /// <summary>Vanilla soil codes by fertility class; natural high fertility is compost, not crafted terra preta.</summary>
        public static readonly string[] FertilityBlockCodes = { "verylow", "low", "medium", "compost" };

        sealed class SoilRule { public int Fertility; public double Topsoil; public bool Peat; }
        readonly Dictionary<string, SoilRule> soils = new(StringComparer.Ordinal);
        readonly SoilRule soilDefault;
        readonly double clayBump, phBump;

        internal GroundSoils(JsonElement root)
        {
            var soilsEl = root.GetProperty("soils");
            SoilRule Soil(JsonElement e)
            {
                var r = new SoilRule { Fertility = Array.IndexOf(Fertility, e.GetProperty("fertility").GetString()), Topsoil = e.GetProperty("topsoil").GetDouble(), Peat = e.TryGetProperty("peat", out var p) && p.GetBoolean() };
                if (r.Fertility < 0) throw new FormatException("unknown fertility " + e.GetProperty("fertility").GetString());
                return r;
            }
            soilDefault = Soil(soilsEl.GetProperty("default"));
            foreach (var s in soilsEl.GetProperty("groups").EnumerateObject()) soils[s.Name] = Soil(s.Value);
            var bump = soilsEl.GetProperty("bump");
            clayBump = bump.GetProperty("clayPct").GetDouble(); phBump = bump.GetProperty("ph").GetDouble();
        }

        /// <summary>Returns fertility (an index into Fertility), humus depth in metres, and whether the soil is peat.</summary>
        public (int Fertility, double Metres, bool Peat) Of(in GroundSample s, Action<string, string> unknown)
        {
            var r = soilDefault;
            if (s.Soil != null && !soils.TryGetValue(s.Soil, out r)) { unknown(GroundFields.Soil, s.Soil); r = soilDefault; }
            int f = r.Fertility;
            if (s.Clay >= clayBump && s.Ph >= phBump && f < ClayBumpFertilityLimit) f++; // base-rich clay loams (Zemgale): one class up
            return (f, r.Topsoil, r.Peat);
        }

        const double PeatTopMetres = 1.5, TopsoilRoundingAllowanceMetres = .15;
        const int ClayBumpFertilityLimit = 2, MinimumSoilBlocks = 1;

        // Keep farmable topsoil at least one block deep at every ground-depth scale: a block per metre rounded up, less 0.15 m,
        // so the second block comes from just over 1.15 m (chernozem 1.2 m: 2 blocks), the third from just over 2.15 m.
        internal double Lay(GroundColumn col, LayerWriter writer, in GroundSample s, int topsoil, int peat, bool peatCover, bool peatSoils, byte peatEvent, Action<string, string> unknown)
        {
            var soil = Of(s, unknown);
            if (soil.Peat && peatSoils && !peatCover)
            {
                col.source = "peat";
                if (peatEvent != 0) col.ev = peatEvent;
                col.Add(peat, Math.Max(MinimumSoilBlocks, writer.Blocks(PeatTopMetres)), PeatTopMetres, true);
                return PeatTopMetres;
            }
            if (!peatCover && !s.Arid)
            {
                col.TopsoilFertility = soil.Fertility;
                col.Add(topsoil, Math.Max(MinimumSoilBlocks, (int)Math.Ceiling(soil.Metres - TopsoilRoundingAllowanceMetres)), soil.Metres, true);
                return soil.Metres;
            }
            return 0;
        }
    }
}
