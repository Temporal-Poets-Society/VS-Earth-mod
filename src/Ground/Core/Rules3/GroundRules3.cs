using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Builds a rules 3 column from ordered events, deposits, thickness and rounding.</summary>
    public sealed class GroundRules3
    {
        public const string Asset = "earth:config/ground-rules-v3.json";
        public const int Version = 3;

        /// <summary>The events that act at a column, in time order (the bedrock and the soil are the column's own steps).</summary>
        public readonly GroundEvent[] Events;
        public IReadOnlyDictionary<string, GroundDeposit> Deposits => deposits;
        /// <summary>Per-material thickness in metres at which its class keeps one block during rounding; 0 for none.</summary>
        public readonly double[] KeepMetres;
        /// <summary>Per-material rounding class that shares KeepMetres and one kept block; null for none.</summary>
        public readonly string[] KeepClass;
        /// <summary>How many blocks the rounding may add to a column so that its kept layers have one each.</summary>
        public readonly int MaxGrowBlocks;
        public readonly bool CategoriesAcrossTileEdges;
        /// <summary>Whether peat soil adds a peat top on mineral cover.</summary>
        public bool SoilPeatTop => peat.SoilPeatTop;
        readonly Peat peat;

        readonly Dictionary<string, GroundDeposit> deposits;
        readonly GroundFloors.Substrate[] beds = new GroundFloors.Substrate[4];
        readonly CoverThickness thickness;
        readonly HashSet<string> seaFloorUnits;
        readonly Dictionary<string, HashSet<string>> floorNeeds = new(StringComparer.Ordinal);
        readonly Slopes slopes;
        /// <summary>Rules 5's clay under a clayey soil (section claySubsoil): the cover tops it lies on, and its choices.</summary>
        readonly HashSet<string> claySubsoilOn;
        readonly EventChoice[] claySubsoil;
        readonly double crestRelief, crestSlope, valleyFloorRelief, slopeSlope, coldMonthBelow;

        static string SectionOf(GroundEventKind kind)
        {
            var parts = GroundEvent.NameOf(kind).Split('-');
            return parts[0] + string.Concat(parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));
        }

        internal GroundRules3(GroundMaterials materials, GroundReliefRules relief, string json)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != Version) throw new FormatException("ground rules 3: version mismatch");
            var names = root.GetProperty("events").EnumerateArray().Select(x => x.GetString()).ToArray();
            if (!names.SequenceEqual(GroundEvent.Names)) throw new FormatException("ground rules 3: events must be " + string.Join(", ", GroundEvent.Names) + " in this order");

            CategoriesAcrossTileEdges = root.GetProperty("categories").GetProperty("acrossTileEdges").GetBoolean();
            var kinds = root.GetProperty("kinds");
            crestRelief = kinds.GetProperty("crestRelief").GetDouble(); crestSlope = kinds.GetProperty("crestSlope").GetDouble();
            valleyFloorRelief = kinds.GetProperty("valleyFloorRelief").GetDouble(); slopeSlope = kinds.GetProperty("slopeSlope").GetDouble();
            coldMonthBelow = kinds.GetProperty("coldMonthBelowC").GetDouble();

            deposits = GroundDeposit.ParseAll(root.GetProperty("deposits"), materials);
            var events = new List<GroundEvent>();
            foreach (GroundEventKind kind in Enum.GetValues(typeof(GroundEventKind)))
            {
                if (kind is GroundEventKind.Bedrock or GroundEventKind.Soil) continue;
                var section = root.GetProperty(SectionOf(kind));
                events.Add(kind switch
                {
                    GroundEventKind.IceRetreat => new IceRetreat(section, deposits),
                    GroundEventKind.Slopes => slopes = new Slopes(section, deposits, relief),
                    GroundEventKind.Peat => peat = new Peat(section, deposits),
                    _ => new EvidenceEvent(kind, section, deposits),
                });
            }
            Events = events.ToArray();
            var bs = root.GetProperty(SectionOf(GroundEventKind.Rivers)).GetProperty("beds");
            foreach (var (name, reach) in new[] { ("slack", ReachWater.Slack), ("flowing", ReachWater.Flowing), ("rapid", ReachWater.Rapid) })
            {
                var b = bs.GetProperty(name);
                beds[(int)reach] = new GroundFloors.Substrate { Material = materials.Index(b.GetProperty("m").GetString()), Metres = b.GetProperty("metres").GetDouble() };
                if (!(beds[(int)reach].Metres > 0)) throw new FormatException("ground rules 3: rivers.beds." + name + ".metres");
            }
            beds[(int)ReachWater.Unknown] = beds[(int)ReachWater.Flowing];
            thickness = new CoverThickness(root.GetProperty("thickness"), deposits);
            var cs = root.GetProperty("claySubsoil");
            claySubsoilOn = new HashSet<string>(cs.GetProperty("on").EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            foreach (var n in claySubsoilOn) if (!deposits.ContainsKey(n)) throw new KeyNotFoundException("ground rules 3: claySubsoil.on names undefined deposit '" + n + "'");
            claySubsoil = cs.GetProperty("choices").EnumerateArray().Select(x => EventChoice.Parse(x, deposits, "claySubsoil")).ToArray();
            foreach (var ch in claySubsoil)
                if (ch.Deposit != null && (ch.Deposit.Event != GroundEventKind.Soil || !ch.Deposit.Fixed || !ch.Deposit.UnderSoil))
                    throw new FormatException("ground rules 3: claySubsoil leaves '" + ch.Deposit.Name + "', not a soil horizon of its own metres under the soil");
            var lakesSeas = root.GetProperty(SectionOf(GroundEventKind.LakesSeas));
            seaFloorUnits = new HashSet<string>(lakesSeas.GetProperty("seaFloorUnits").EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            foreach (var f in lakesSeas.GetProperty("floorNeeds").EnumerateObject())
            {
                var need = new HashSet<string>(f.Value.EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
                foreach (var n in need) if (!deposits.ContainsKey(n)) throw new KeyNotFoundException("ground rules 3: lakesSeas.floorNeeds names undefined deposit '" + n + "'");
                floorNeeds[f.Name] = need;
            }

            KeepMetres = new double[materials.Count];
            KeepClass = new string[materials.Count];
            var rd = root.GetProperty("rounding");
            MaxGrowBlocks = rd.GetProperty("maxGrowBlocks").GetInt32();
            if (MaxGrowBlocks < 0) throw new FormatException("ground rules 3: rounding.maxGrowBlocks");
            foreach (var k in rd.GetProperty("keepMetres").EnumerateObject())
            {
                if (Array.IndexOf(MaterialClasses.All, k.Name) < 0) throw new KeyNotFoundException("ground rules 3: rounding keeps unknown class '" + k.Name + "'");
                double metres = k.Value.GetDouble();
                if (!(metres > 0)) throw new FormatException("ground rules 3: rounding.keepMetres." + k.Name);
                for (int m = 0; m < KeepMetres.Length; m++) if (MaterialClasses.Of(materials.Names[m]) == k.Name) { KeepMetres[m] = metres; KeepClass[m] = k.Name; }
            }
        }

        /// <summary>Classifies relief as crest, slope, plain, valley floor, or unknown when relief is unavailable.</summary>
        public string LandformOf(in GroundPlace p)
        {
            if (!p.HasRelief) return Landforms[4];
            if (p.Relief >= crestRelief || p.Slope >= crestSlope) return Landforms[0];
            if (p.Relief <= valleyFloorRelief) return Landforms[3];
            if (p.Slope >= slopeSlope) return Landforms[1];
            return Landforms[2];
        }

        /// <summary>Crest, slope, plain, valley floor and unknown, in the order LandformOf returns them.</summary>
        public static readonly string[] Landforms = { "crest", "slope", "plain", "valley floor", "unknown" };

        /// <summary>Cold below the coldest-month threshold in degrees C, otherwise temperate, including unknown temperatures.</summary>
        public string ClimateOf(in GroundPlace p) => p.HasTemperature && p.TCold < coldMonthBelow ? "cold" : "temperate";

        /// <summary>Runs every event in order, then applies cover thickness, then (rules 5) the clay under a clayey soil.</summary>
        public void Plan(in GroundContext c, ref GroundSample s)
        {
            s.Plan = default;
            foreach (var e in Events) if (e.ActsOn(c.Place)) e.Act(c, ref s);
            if (s.Plan.Count == 0) throw new InvalidOperationException("ground rules 3: no event left a deposit at " + c.Lat + ", " + c.Lon + " (weathering's last choice must hold everywhere)");
            s.Cover = s.Plan.Youngest.Name;
            s.CoverRegion = null;
            thickness.Apply(c, ref s, slopes);
            // rules 5: after the thickness, so the clay changes neither it nor the outcrops (s.Cover keeps the cover's name)
            if (GroundColumnFacts.ClaySubsoil(c.Place.GroundRules)) ClayUnderClayeySoil(c, ref s);
        }

        /// <summary>
        /// Rules 5 (EA-0167, decision 0131): the clay under a clayey soil. Where the soil map says the soil is clayey (SoilGrids'
        /// clay at 15-30 cm, and the soil groups whose subsoil is clay by definition), the first matching choice's 1.5 m of raw
        /// clay lies right under the topsoil, as the youngest deposit: on land never under ice (glaciated land keeps the ice
        /// retreat's clay, fitted to the Swedish wells), when the cover's top is one that weathers into such a soil, and not on
        /// a bare outcrop.
        /// </summary>
        void ClayUnderClayeySoil(in GroundContext c, ref GroundSample s)
        {
            if (c.Place.Surface != GroundSurface.Land || c.Glaciated || !(s.QuaternaryMetres > 0) || s.Plan.Count == 0 || !claySubsoilOn.Contains(s.Plan.Youngest.Name)) return;
            foreach (var ch in claySubsoil)
                if (ch.Holds(c, s)) { if (ch.Deposit != null) s.Plan.Add(ch.Deposit); return; }
        }

        /// <summary>Separates land-derived coast units from sea-floor units.</summary>
        public string UnitOf(string unit, in GroundPlace p, out string coastUnit)
        {
            bool fill = unit != null && p.Surface == GroundSurface.Water && !p.Lake && !seaFloorUnits.Contains(unit);
            coastUnit = fill ? unit : null;
            return fill ? null : unit;
        }

        internal string FloorZoneAt(GroundFloors floors, GroundData data, long seed, double lat, double lon, in GroundPlace place, in GroundSample s)
        {
            string top = s.Plan.Youngest?.Name;
            foreach (var (when, cls) in floors.Zones)
            {
                if (floorNeeds.TryGetValue(cls, out var need) && (top == null || !need.Contains(top))) continue;
                if (when.Holds(data, seed, lat, lon, place, s.Soil)) return cls;
            }
            return null;
        }

        internal IEnumerable<string> FloorClasses => floorNeeds.Keys;

        internal GroundFloors.Substrate RiverBedOf(ReachWater reach) => beds[(int)reach];

        /// <summary>Whether wind-blown sand keeps no topsoil in a river's flood.</summary>
        public static bool WindSand(in GroundSample s) => s.Plan.Youngest?.WindSand == true;

        public static bool PeatTop(in GroundSample s, int peat) => s.Plan.Youngest is { } d && d.Layers[0].Material == peat;
    }
}
