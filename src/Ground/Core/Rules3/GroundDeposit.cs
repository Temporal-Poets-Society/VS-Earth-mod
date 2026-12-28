using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>A ground event's layered deposit and how much cover it takes.</summary>
    public sealed class GroundDeposit
    {
        public string Name;
        public GroundEventKind Event;
        /// <summary>Fraction of the remaining cover taken on older deposits; 0 when Metres or Whole is used.</summary>
        public double Share;
        /// <summary>Its own thickness (m), at most the cover's; 0 otherwise.</summary>
        public double Metres;
        /// <summary>It is the whole cover: every older deposit goes.</summary>
        public bool Whole;
        /// <summary>Fallback and maximum cover thickness in metres; TypicalMetres is NaN when the deposit has no limits.</summary>
        public double TypicalMetres = double.NaN, MaxMetres = double.PositiveInfinity;
        public bool HasLimits => !double.IsNaN(TypicalMetres);
        /// <summary>Older events' deposits it takes away (glaciation and rivers the weathering).</summary>
        public GroundEventKind[] Removes = Array.Empty<GroundEventKind>();
        /// <summary>Relief moves the cover where this is the youngest deposit (false: wind, ash and ice mantle the land).</summary>
        public bool MovedByRelief = true;
        /// <summary>Wind-blown sand keeps no topsoil in a desert river's flood.</summary>
        public bool WindSand;
        /// <summary>A soil horizon (rules 5's clay subsoil): its own metres start under the topsoil, which otherwise covers the top
        /// of the cover.</summary>
        public bool UnderSoil;
        internal GroundLayer[] Layers;
        public bool Fixed => Metres > 0;

        internal static GroundDeposit Parse(string name, JsonElement e, GroundMaterials materials)
        {
            var d = new GroundDeposit
            {
                Name = name, Event = GroundEvent.Parse(e.GetProperty("event").GetString()), Layers = materials.ParseLayers(e.GetProperty("layers")),
                Share = e.TryGetProperty("share", out var sh) ? sh.GetDouble() : 0, Metres = e.TryGetProperty("metres", out var me) ? me.GetDouble() : 0,
                Whole = e.TryGetProperty("whole", out var wh) && wh.GetBoolean(),
                TypicalMetres = e.TryGetProperty("typicalMetres", out var ty) ? ty.GetDouble() : double.NaN,
                MaxMetres = e.TryGetProperty("maxMetres", out var mx) ? mx.GetDouble() : double.PositiveInfinity,
                Removes = e.TryGetProperty("removes", out var rm) ? rm.EnumerateArray().Select(x => GroundEvent.Parse(x.GetString())).ToArray() : Array.Empty<GroundEventKind>(),
                MovedByRelief = !e.TryGetProperty("relief", out var rf) || rf.GetBoolean(),
                WindSand = e.TryGetProperty("windSand", out var ws) && ws.GetBoolean(),
                UnderSoil = e.TryGetProperty("underSoil", out var us) && us.GetBoolean(),
            };
            int ways = (d.Whole ? 1 : 0) + (d.Fixed ? 1 : 0) + (d.Share > 0 ? 1 : 0);
            if (ways != 1 || d.Share >= 1 || !double.IsFinite(d.Metres) || d.Metres < 0)
                throw new FormatException("ground rules 3: deposit " + name + " needs one of a share between 0 and 1, its own metres, or whole");
            if (d.Layers.Length == 0) throw new FormatException("ground rules 3: deposit " + name + " has no layers");
            if (d.HasLimits ? !(d.TypicalMetres > 0) || !(d.MaxMetres >= d.TypicalMetres) : d.Whole || e.TryGetProperty("maxMetres", out _))
                throw new FormatException("ground rules 3: deposit " + name + " needs a positive typicalMetres (a whole one always) and maxMetres no smaller");
            foreach (var r in d.Removes) if (r >= d.Event) throw new FormatException($"ground rules 3: deposit {name} can only remove older events' deposits");
            if (d.UnderSoil && !d.Fixed) throw new FormatException("ground rules 3: deposit " + name + " lies under the soil, so it needs its own metres");
            return d;
        }

        internal static Dictionary<string, GroundDeposit> ParseAll(JsonElement section, GroundMaterials materials)
        {
            var all = new Dictionary<string, GroundDeposit>(StringComparer.Ordinal);
            foreach (var p in section.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Object) all[p.Name] = Parse(p.Name, p.Value, materials);
            return all;
        }
    }
}
