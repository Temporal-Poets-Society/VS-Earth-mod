using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Places bog and wooded peatland using GLWD v2 shares, landform and patch draws.</summary>
    public sealed class Peat : EvidenceEvent
    {
        readonly bool byPeatland;
        /// <summary>Whether peat soil tops mineral cover; false prevents doubling GLWD's peat.</summary>
        public readonly bool SoilPeatTop;
        readonly double cellDegrees;
        readonly Dictionary<string, double> landform = new(StringComparer.Ordinal);

        internal Peat(JsonElement e, IReadOnlyDictionary<string, GroundDeposit> deposits) : base(GroundEventKind.Peat, e, deposits)
        {
            SoilPeatTop = e.GetProperty("soilPeatTop").GetBoolean();
            if (!e.TryGetProperty("peatland", out var p)) return;
            byPeatland = true;
            cellDegrees = p.GetProperty("cellDegrees").GetDouble();
            if (!(cellDegrees > 0)) throw new FormatException("ground rules 3: peat.peatland.cellDegrees must be positive");
            foreach (var l in p.GetProperty("landform").EnumerateObject())
            {
                if (Array.IndexOf(GroundRules3.Landforms, l.Name) < 0) throw new FormatException("ground rules 3: peat.peatland names unknown landform '" + l.Name + "'");
                double f = l.Value.GetDouble();
                if (!(f >= 0)) throw new FormatException("ground rules 3: peat.peatland.landform." + l.Name + " must be 0 or more");
                landform[l.Name] = f;
            }
        }

        public override void Act(in GroundContext c, ref GroundSample s)
        {
            if (byPeatland)
            {
                landform.TryGetValue(c.Landform, out double f);
                double odds = Math.Min(1, c.Place.PeatShare * f);
                // one draw per patch: a share of the land, not of each column
                if (!(odds > 0) || Patches.Unit(c.Lat, c.NoiseLon, c.Seed, cellDegrees, 7511, 7513, 7517) >= odds) return;
            }
            base.Act(c, ref s);
        }
    }
}
