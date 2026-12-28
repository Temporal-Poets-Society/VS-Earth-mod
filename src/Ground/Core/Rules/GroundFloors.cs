using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    sealed class GroundFloors
    {
        public sealed class Substrate { public int Material; public double Metres; }

        readonly Dictionary<string, Substrate> seabed = new(StringComparer.Ordinal);
        readonly Substrate seabedDefault, riverBed, beach;
        readonly List<(GroundCondition When, string Class)> zones = new();
        internal IReadOnlyList<(GroundCondition When, string Class)> Zones => zones;
        internal bool HasClass(string cls) => seabed.ContainsKey(cls);
        readonly int shoreGravel, shoreMud, shoreCarbonate, shoreTephra;

        /// <summary>A steeper shore is bare rock unless OSM maps a beach.</summary>
        public const double ShoreCliffSlope = 1.0;
        const double ShoreGravelMetres = 1.5, ShoreMudMetres = 2;
        // Coast stretches retain the frozen shore pattern and gentle-ground cutoff.
        const double ShorePatchLongitudeDegrees = .016, ShorePatchLatitudeDegrees = .009, ShoreGravelThreshold = .5, GentleGroundSlope = 0.15;
        const int ShorePatchSalt = 7070;

        internal GroundFloors(JsonElement root, GroundMaterials materials)
        {
            shoreGravel = materials.Index("gravel"); shoreMud = materials.Index("mud");
            shoreCarbonate = materials.IndexOrNone("carbonate-sand"); shoreTephra = materials.IndexOrNone("tephra");
            var sb = root.GetProperty("seabed");
            Substrate Sub(JsonElement e) => new Substrate { Material = materials.Index(e.GetProperty("m").GetString()), Metres = e.GetProperty("metres").GetDouble() };
            foreach (var c in sb.GetProperty("classes").EnumerateObject()) seabed[c.Name] = Sub(c.Value);
            seabedDefault = Sub(sb.GetProperty("default")); riverBed = Sub(sb.GetProperty("riverBed"));
            beach = new Substrate { Material = materials.BeachSand, Metres = sb.GetProperty("beachMetres").GetDouble() };
            if (sb.TryGetProperty("zones", out var zs))
                foreach (var z in zs.EnumerateArray())
                {
                    string cls = z.GetProperty("class").GetString();
                    if (!seabed.ContainsKey(cls)) throw new KeyNotFoundException("seabed zone names undefined class '" + cls + "'");
                    zones.Add((GroundCondition.Parse(z), cls));
                }
        }

        /// <summary>The sea floor class of the rules' zones at an unmapped place under water, null for none.</summary>
        public string ZoneAt(GroundData data, long seed, double lat, double lon, in GroundPlace place, string soil)
        {
            foreach (var (when, cls) in zones)
                if (when.Holds(data, seed, lat, lon, place, soil)) return cls;
            return null;
        }

        internal double Lay(GroundColumn col, LayerWriter writer, in GroundSample s, GroundSurface surface, ref double q, long seed, Action<string, string> unknown, Substrate riverBed)
        {
            if (surface == GroundSurface.Beach && s.Shore != 0)
            {
                var sub = ShoreSubstrate(s, seed, out bool bare);
                col.source = "shore " + sub.Name;
                if (bare) { q = 0; return 0; }
                if (!(sub.Metres > 0)) return 0;
                col.Add(sub.Material, Math.Max(Math.Max(1, writer.Blocks(sub.Metres)), s.ShoreRiseBlocks + 1), sub.Metres, true);
                return sub.Metres;
            }
            if (surface == GroundSurface.Water && s.Shore != 0)
            {
                var floor = ShoreSubstrate(s, seed, out bool bare, shallows: true);
                col.source = "shallows " + floor.Name;
                if (bare) { q = 0; return 0; }
                if (!(floor.Metres > 0)) return 0;
                col.Add(floor.Material, Math.Max(1, writer.Blocks(floor.Metres)), floor.Metres, true);
                return floor.Metres;
            }
            var f = FloorOf(surface, s.Seabed, unknown, riverBed);
            if (!(f.Metres > 0)) return 0;
            col.Add(f.Material, Math.Max(1, writer.Blocks(f.Metres)), f.Metres, true);
            return f.Metres;
        }

        public Substrate FloorOf(GroundSurface surface, string seabedClass, Action<string, string> unknown, Substrate riverBedOf = null)
        {
            Substrate sub = surface == GroundSurface.Beach ? beach : surface == GroundSurface.RiverBed ? riverBedOf ?? riverBed : seabedDefault;
            if (surface == GroundSurface.Water && seabedClass != null)
            {
                if (seabed.TryGetValue(seabedClass, out var mapped)) sub = mapped;
                else unknown(GroundFields.Seabed, seabedClass);
            }
            return sub;
        }

        /// <summary>The shore strip's material; <paramref name="bare"/> means no loose cover. An unknown slope (NaN: no relief
        /// read, which the game never gives, as its terrain has a height everywhere) is neither steep nor gentle: never a cliff,
        /// and thin or weathered cover gets gravel only from an OSM beach (EA-0271).</summary>
        public (int Material, double Metres, string Name) ShoreSubstrate(in GroundSample s, long seed, out bool bare, bool shallows = false)
        {
            bare = false;
            var sand = (beach.Material, beach.Metres, "sand");
            var gravel = (shoreGravel, ShoreGravelMetres, "gravel");
            var mud = (shoreMud, ShoreMudMetres, "mud");
            // sand or gravel along whole stretches of a coast (about a kilometre), not in blotches (shore rules 1 drew 40 m
            // patches, which a wide beach showed as camouflage)
            bool patchGravel = StableHash.Noise(s.NoiseLon / ShorePatchLongitudeDegrees, s.Lat / ShorePatchLatitudeDegrees, seed, ShorePatchSalt) < ShoreGravelThreshold;
            var mixed = patchGravel ? gravel : sand;
            switch (s.Shore)
            {
                case ShoreMaterialData.Sand: return sand;
                case ShoreMaterialData.Gravel: return gravel;
                case ShoreMaterialData.Mixed: return mixed;
                case ShoreMaterialData.Mud: return mud;
                case ShoreMaterialData.Rock: bare = true; return (0, 0, "rock");
            }
            bool osmBeach = s.Shore == ShoreMaterialData.Beach;
            bool steep = !double.IsNaN(s.Slope) && s.Slope > ShoreCliffSlope;
            if (steep && !osmBeach) { bare = true; return (0, 0, "rock (cliff)"); }
            // the mapped sea floor speaks for the shallows only: a basin's mud is not the shore's (the Gulf of Finland's
            // EMODnet mud laid silt over its low islands)
            if (shallows && s.Seabed != null && s.SeabedSource != null)
            {
                switch (s.Seabed)
                {
                    case "2. Sand": case "13. muddy Sand": return sand;
                    case "3. Coarse-grained sediment": return gravel;
                    case "4. Mixed sediment": return mixed;
                    case "11. Mud": case "12. sandy Mud": return mud;
                    case "5. Rock & boulders":
                        if (osmBeach) return gravel;
                        bare = true; return (0, 0, "rock (sea floor)");
                }
            }
            // Scoured thin and knob till is bare away from OSM beaches; coarse height cells miss these gentle-looking rocky shores.
            if (s.Cover is "thin-till" or "knob-till" && !osmBeach) { bare = true; return (0, 0, "rock (scoured till)"); }
            switch (s.Cover)
            {
                case "dune": case "dune-on-till": case "sand-sheet": case "coastal": case "marine": case "marine-on-till":
                case "delta": case "alluvium": case "alluvium-on-till": case "outwash": case "sediment": case "sand-on-saprolite":
                    return sand;
                case "carbonate-shelf": case "residual-karst":
                    return shoreCarbonate >= 0 ? (shoreCarbonate, beach.Metres, "carbonate sand") : sand;
                case "tephra":
                    return shoreTephra >= 0 ? (shoreTephra, beach.Metres, "tephra sand") : sand;
                case "till": case "thin-till": case "knob-till": case "loess-on-till": case "colluvium": case "fan": case "esker-gravel":
                    // Glaciated shield shores are stony rather than sandy.
                    return s.Province == "shield" ? gravel : mixed;
                case "peat": case "peat-on-till": case "mire-peat": case "lakeclay": case "lake": case "playa": case "pelagic-clay": case "ice-lake-clay":
                    return osmBeach ? sand : mud;
                case "thin": case "residual": case "residual-mafic": case "saprolite": case "saprolite-mafic": case "laterite":
                case "calcrete": case "gypcrete":
                    if (osmBeach || (!double.IsNaN(s.Slope) && s.Slope < GentleGroundSlope)) return gravel;
                    bare = true; return (0, 0, "rock");
            }
            return sand;
        }
    }
}
