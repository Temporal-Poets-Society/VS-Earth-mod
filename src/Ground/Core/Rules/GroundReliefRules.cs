using System;
using System.Text.Json;

namespace EarthMap.Core
{
    // Relief moves cover from crests to hollows; neighbourhood normalisation preserves the data's total.
    sealed class GroundReliefRules
    {
        /// <summary>The radius (real m) for the mean ground around a place, 0 when the rules have no relief section.</summary>
        public readonly double RadiusMetres;
        readonly double scale, min, max, slopeHalf;
        readonly GroundCondition when;

        public GroundReliefRules(JsonElement root)
        {
            if (!root.TryGetProperty("relief", out var rf)) return;
            RadiusMetres = rf.GetProperty("radiusMetres").GetDouble();
            scale = rf.GetProperty("scaleMetres").GetDouble();
            min = rf.GetProperty("min").GetDouble(); max = rf.GetProperty("max").GetDouble();
            slopeHalf = rf.GetProperty("slopeHalf").GetDouble();
            when = rf.TryGetProperty("when", out var rw) ? GroundCondition.Parse(rw) : null;
        }

        /// <summary>The cover factor for a place's height above the mean ground, before the slope and the neighbourhood norm.</summary>
        public double Weight(double relief) => Math.Clamp(Math.Exp(-relief / scale), min, max);

        /// <summary>Whether the relief moves cover at this place (relief known, the section's condition holds).</summary>
        public bool Applies(GroundData data, long seed, double lat, double lon, in GroundPlace place, string soil)
            => place.HasRelief && RadiusMetres > 0 && (when == null || when.Holds(data, seed, lat, lon, place, soil));

        /// <summary>The cover factor: crests and steep slopes shed it, hollows and valley floors collect it.</summary>
        public double Factor(in GroundPlace place)
        {
            double sl = place.Slope / slopeHalf;
            return Weight(place.Relief) / (1 + sl * sl) / (place.ReliefNorm > 0 ? place.ReliefNorm : 1);
        }
    }
}
