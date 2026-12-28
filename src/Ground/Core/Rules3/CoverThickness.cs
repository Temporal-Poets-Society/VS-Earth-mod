using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    sealed class CoverThickness
    {
        sealed class Rule
        {
            public string Name; public GroundCondition When; public string[] Sources; public HashSet<string> Deposits;
            public double Scale = 1, MinMetres, MaxMetres = double.PositiveInfinity;
        }
        readonly List<Rule> rules = new();
        readonly Outcrop outcrop;

        internal CoverThickness(JsonElement section, IReadOnlyDictionary<string, GroundDeposit> deposits)
        {
            foreach (var t in section.GetProperty("rules").EnumerateArray())
            {
                var p = GroundCondition.ParseThicknessRule(t, "deposits");
                var rule = new Rule
                {
                    Name = p.Name, When = p.When, Sources = p.Sources, Deposits = p.Filter,
                    Scale = p.Scale, MinMetres = p.MinMetres, MaxMetres = p.MaxMetres,
                };
                foreach (var d in rule.Deposits ?? Enumerable.Empty<string>()) if (!deposits.ContainsKey(d)) throw new KeyNotFoundException("ground rules 3: thickness rule '" + rule.Name + "' names undefined deposit '" + d + "'");
                rules.Add(rule);
            }
            outcrop = new Outcrop(section.GetProperty("outcrop"), deposits);
        }

        internal void Apply(in GroundContext c, ref GroundSample s, Slopes slopes)
        {
            // the limits of the youngest deposit that has its own (the oldest always has: whole deposits do)
            double typical = double.NaN, max = double.PositiveInfinity;
            for (int i = s.Plan.Count - 1; i >= 0 && double.IsNaN(typical); i--)
                if (s.Plan.Deposit(i).HasLimits) { typical = s.Plan.Deposit(i).TypicalMetres; max = s.Plan.Deposit(i).MaxMetres; }
            if (double.IsNaN(typical)) typical = 0;
            if (!c.Data.TryNumber(GroundFields.Quaternary, c.Lat, c.Lon, out s.QuaternaryMetres, out s.QSource)) s.QuaternaryMetres = typical;
            else
                foreach (var t in rules)
                {
                    if (t.Deposits != null && !Holds(s.Plan, t.Deposits)) continue;
                    if (t.When.TryThicknessCorrection(t.Name, t.Sources, t.Scale, t.MinMetres, t.MaxMetres,
                        c.Data, c.Seed, c.Lat, c.Lon, c.Place, s.Soil, s.QSource, ref s.QuaternaryMetres, ref s.QRule)) break;
                }
            var place = c.Place;
            s.Relief = place.HasRelief ? place.Relief : double.NaN; s.Slope = place.HasRelief ? place.Slope : double.NaN;
            s.ReliefFactor = slopes.Factor(c, s);
            s.QuaternaryMetres *= s.ReliefFactor;
            s.QuaternaryMetres = Math.Min(s.QuaternaryMetres, max);
            if (outcrop.Bare(c, s)) { s.QuaternaryMetres = 0; s.QRule = "outcrop"; }
        }

        static bool Holds(in GroundPlan plan, HashSet<string> names)
        {
            for (int i = 0; i < plan.Count; i++) if (names.Contains(plan.Deposit(i).Name)) return true;
            return false;
        }
    }
}
