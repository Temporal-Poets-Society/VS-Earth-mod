using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    sealed class EventChoice
    {
        public GroundDeposit Deposit;
        HashSet<string> units, coastUnits;
        bool noUnit;
        bool? glaciated;
        HashSet<string> landform, notLandform, notOn;
        GroundCondition when;

        internal static EventChoice Parse(JsonElement e, IReadOnlyDictionary<string, GroundDeposit> deposits, string eventName)
        {
            var c = new EventChoice { when = GroundCondition.Parse(e) };
            var dep = e.GetProperty("deposit");
            if (dep.ValueKind != JsonValueKind.Null && !deposits.TryGetValue(dep.GetString(), out c.Deposit))
                throw new KeyNotFoundException($"ground rules 3: {eventName} leaves undefined deposit '{dep.GetString()}'");
            if (e.TryGetProperty("units", out var us))
            {
                c.units = new HashSet<string>(us.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
                c.noUnit = c.units.Remove("none");
            }
            if (e.TryGetProperty("coastUnits", out var cu)) c.coastUnits = new HashSet<string>(cu.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            if (e.TryGetProperty("glaciated", out var gl)) c.glaciated = gl.GetBoolean();
            if (e.TryGetProperty("landform", out var lf)) c.landform = new HashSet<string>(lf.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            if (e.TryGetProperty("notLandform", out var nl)) c.notLandform = new HashSet<string>(nl.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            if (e.TryGetProperty("notOn", out var no))
            {
                c.notOn = new HashSet<string>(no.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
                foreach (var n in c.notOn) if (!deposits.ContainsKey(n)) throw new KeyNotFoundException($"ground rules 3: {eventName} names undefined deposit '{n}' in notOn");
            }
            return c;
        }

        public bool Holds(in GroundContext c, in GroundSample s)
        {
            if (units != null && !(s.CoverUnit == null ? noUnit : units.Contains(s.CoverUnit))) return false;
            if (coastUnits != null && (s.CoastUnit == null || !coastUnits.Contains(s.CoastUnit))) return false;
            if (glaciated != null && c.Glaciated != glaciated.Value) return false;
            if (landform != null && !landform.Contains(c.Landform)) return false;
            if (notLandform != null && notLandform.Contains(c.Landform)) return false;
            if (notOn != null && s.Plan.Count > 0 && notOn.Contains(s.Plan.Deposit(0).Name)) return false;
            return when.Holds(c.Data, c.Seed, c.Lat, c.Lon, c.Place, s.Soil);
        }
    }

    /// <summary>An event that leaves the deposit selected by its first matching choice.</summary>
    public class EvidenceEvent : GroundEvent
    {
        readonly GroundEventKind kind;
        readonly EventChoice[] choices;
        public override GroundEventKind Kind => kind;

        internal EvidenceEvent(GroundEventKind kind, JsonElement section, IReadOnlyDictionary<string, GroundDeposit> deposits)
        {
            this.kind = kind;
            ReadSurfaces(section);
            choices = section.GetProperty("choices").EnumerateArray().Select(x => EventChoice.Parse(x, deposits, NameOf(kind))).ToArray();
        }

        internal bool Choose(in GroundContext c, in GroundSample s, out GroundDeposit deposit)
        {
            foreach (var ch in choices)
                if (ch.Holds(c, s)) { deposit = ch.Deposit; return true; }
            deposit = null;
            return false;
        }

        public override void Act(in GroundContext c, ref GroundSample s)
        {
            if (Choose(c, s, out var d) && d != null) s.Plan.Add(d);
        }
    }
}
