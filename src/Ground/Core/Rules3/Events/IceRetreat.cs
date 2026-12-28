using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Places meltwater gravel, sand and clay in patches on glaciated till.</summary>
    public sealed class IceRetreat : EvidenceEvent
    {

        readonly HashSet<string> tills;
        readonly HashSet<string> meltwaterUnits;
        readonly double cellDegrees;
        readonly GroundDeposit gravel, sand, clay;
        /// <summary>[from clay %, factor] on the clay prior; the last row at or below the place's clay wins.</summary>
        readonly (double From, double Factor)[] clayOdds;
        // [from metres above the highest shoreline, factor] on the clay prior; the last row at or below the height wins.
        readonly (double From, double Factor)[] shorelineOdds;
        readonly Dictionary<string, (double Gravel, double Sand, double Clay)> priors = new(StringComparer.Ordinal);

        internal IceRetreat(JsonElement e, IReadOnlyDictionary<string, GroundDeposit> deposits) : base(GroundEventKind.IceRetreat, e, deposits)
        {
            tills = new HashSet<string>(e.GetProperty("tills").EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            foreach (var t in tills) if (!deposits.TryGetValue(t, out var td) || td.Event != GroundEventKind.Glaciation) throw new KeyNotFoundException("ground rules 3: iceRetreat's tills name '" + t + "', not a glaciation deposit");
            cellDegrees = e.GetProperty("cellDegrees").GetDouble();
            if (!(cellDegrees > 0)) throw new FormatException("ground rules 3: iceRetreat.cellDegrees must be positive");
            var d = e.GetProperty("meltwater");
            GroundDeposit Of(string k) => deposits.TryGetValue(d.GetProperty(k).GetString(), out var x) && x.Event == GroundEventKind.IceRetreat && !x.Whole ? x
                : throw new KeyNotFoundException("ground rules 3: iceRetreat.meltwater." + k + " is not an ice retreat deposit on older ones");
            gravel = Of("gravel"); sand = Of("sand"); clay = Of("clay");
            meltwaterUnits = new HashSet<string>(d.GetProperty("units").EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            clayOdds = e.GetProperty("clayOdds").EnumerateArray().Select(x => (x[0].GetDouble(), x[1].GetDouble())).ToArray();
            shorelineOdds = e.GetProperty("shorelineOdds").EnumerateArray().Select(x => (x[0].GetDouble(), x[1].GetDouble())).ToArray();
            for (int i = 0; i < shorelineOdds.Length; i++)
                if (!(shorelineOdds[i].Factor >= 0) || i > 0 && !(shorelineOdds[i].From > shorelineOdds[i - 1].From))
                    throw new FormatException("ground rules 3: iceRetreat.shorelineOdds rows must rise in metres, factors 0 or more");
            foreach (var p in e.GetProperty("priors").EnumerateObject())
            {
                var v = (p.Value.GetProperty("gravel").GetDouble(), p.Value.GetProperty("sand").GetDouble(), p.Value.GetProperty("clay").GetDouble());
                if (v.Item1 < 0 || v.Item2 < 0 || v.Item3 < 0 || v.Item1 + v.Item2 + v.Item3 > 1) throw new FormatException("ground rules 3: iceRetreat prior " + p.Name);
                priors[p.Name] = v;
            }
        }

        public override void Act(in GroundContext c, ref GroundSample s)
        {
            if (Choose(c, s, out var chosen)) { if (chosen != null) s.Plan.Add(chosen); return; }
            if (c.Place.Surface != GroundSurface.Land || !c.Glaciated || s.Plan.Count == 0 || !tills.Contains(s.Plan.Deposit(0).Name) || !meltwaterUnits.Contains(s.CoverUnit ?? "none")) return;
            if (!priors.TryGetValue(c.Climate + "/" + c.Landform, out var pr) && !priors.TryGetValue(c.Landform, out pr)) return;
            double clayShare = pr.Clay;
            if (!double.IsNaN(s.Clay))
                foreach (var (from, factor) in clayOdds) if (s.Clay >= from) clayShare = pr.Clay * factor;
            // clay settled below the highest shoreline, under the sea or an ice lake; above it only in small ice-dammed lakes
            if (shorelineOdds.Length > 0 && !double.IsNaN(c.Place.Elevation) && c.Data.TryNumber(GroundFields.Shoreline, c.Lat, c.Lon, out double shoreline, out _))
            {
                double above = c.Place.Elevation - shoreline, f = 1;
                foreach (var (from, factor) in shorelineOdds) if (above >= from) f = factor;
                clayShare *= f;
            }
            clayShare = Math.Min(clayShare, 1 - pr.Gravel - pr.Sand);
            // one draw per patch: a share of the patches, not of each column
            double u = Patches.Unit(c.Lat, c.NoiseLon, c.Seed, cellDegrees, 7311, 7313, 7317);
            GroundDeposit d = u < pr.Gravel ? gravel : u < pr.Gravel + pr.Sand ? sand : u < pr.Gravel + pr.Sand + clayShare ? clay : null;
            if (d != null) s.Plan.Add(d);
        }
    }
}
