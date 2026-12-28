using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using EarthMap.Core;
using static EarthMap.Core.StorySites;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Datastructures;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Moves vanilla's story locations onto suitable real land. Vanilla picks each location at a random offset from
    /// its parent (spawn, or an earlier location). We keep those distances, anchor the chain at the Earth spawn, try the
    /// four mirror images of each offset and search around each for the best site, at least 75% of vanilla's distance
    /// from spawn and from the parent (since 0.15.5: free mirrors once folded the village back to spawn). Land with no room for
    /// that takes them nearer by, and only a place with no land at all sends them over the sea (EA-0446;
    /// <see cref="StorySites"/>):
    ///  - surface buildings (village, Tobias' cave, lazaret, treasure hunter): dry, fairly even, ice-free lowland, or even ground higher
    ///    up where there is none. Since
    ///    0.14.8 only the building's own footprint is levelled, at the ground's own height there, with a short blend
    ///    (vanilla forces a "veryflat" landform over 200 blocks, which our terrain ignores). Tobias' cave brings its own
    ///    hill, so it looks for hilly surroundings where that hill fits in.
    ///  - the devastation area (its blight spreads far beyond its building, over whatever terrain is there) stays at
    ///    vanilla's own spot when that is dry land, else moves to the nearest dry land (with none near, it searches
    ///    around the mirror images of its offset like the others); only its tower's footprint is
    ///    levelled, at the local height. (Before 0.14.8 it got a disc over its 800-block landform radius at sea level + 1.)
    ///  - the resonance archive (underground): dry land at least a few blocks above sea level, no flattening.
    /// Runs once per world, right after vanilla (and Cylinder World) placed them and before any chunk exists;
    /// <see cref="ApplyHeights"/> then sets their heights at every start. The searches read Earth's included heights, not
    /// full GLO-90 (0051); only the chosen site's ground is measured on the world's own heights.
    /// </summary>
    public static class StoryPlacer
    {
        /// <summary>StorySearchRadius bounds (blocks): 0 used to search forever, a huge one scans for minutes at startup.</summary>
        const double MinSearchRadius = 64, MaxSearchRadius = 50_000, DefaultSearchRadius = 3000;
        /// <summary>Levelled pad around a building's footprint: flat this far beyond it, then a blend.</summary>
        const double PadMargin = 8, MinPadBlend = 32;
        /// <summary>A building whose blocks stand this high above its edges brings its own hill (Tobias' cave).</summary>
        const int HillRelief = 30;
        /// <summary>A story structure's building (WorldGenStoryStructure.schematicData, internal), bound by PatchVanilla
        /// (StorySchematics); null, with PatchVanilla's line at start, when a game update renamed or changed it: surface
        /// buildings then stay at vanilla's sites and no story location gets Earth's height.</summary>
        internal static HarmonyLib.AccessTools.FieldRef<WorldGenStoryStructure, BlockSchematicPartial> SchematicRef;

        /// <summary>A planned move of one story location, applied only after every location has been planned.</summary>
        sealed class Move
        {
            public StoryStructureLocation Loc;
            public string Code;
            public int Dx, Dz;
            public Kind Kind;
            public FlatZoneData Zone;
            public double MeanTop, FromParent, VanillaFromSpawn;
        }

        /// <summary>
        /// Moves the story locations to suitable land. All in two steps: every location is planned first (searches only, nothing
        /// changed), then the moves are applied. A failure while planning therefore leaves vanilla's positions untouched.
        /// </summary>
        internal static void Place(ICoreServerAPI sapi, EarthRoot root, ILogger log)
        {
            var p = root.Params;
            var model = root.Model;
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>();
            if (story?.Structures == null)
            {
                log.Notification("No story locations in this world.");
                return;
            }
            var scfg = ((IStoryStructureSystem)story).scfg;
            if (scfg?.Structures == null) return;

            // vanilla anchored the chain at the map centre; Cylinder World moved it to its spawn (Earth's own since 0.15.5,
            // Cylinder World 0.11.11)
            double ax = sapi.WorldManager.MapSizeX / 2.0, az = sapi.WorldManager.MapSizeZ / 2.0;
            var cw = CylinderCompat.TryGet(sapi);
            if (cw != null && cw.SpawnZ > 0) { ax = cw.SpawnX; az = cw.SpawnZ; }

            var oldPos = new Dictionary<string, (double x, double z)>();
            foreach (var (code, loc) in story.Structures) oldPos[code] = (loc.CenterPos.X, loc.CenterPos.Z);
            var newPos = new Dictionary<string, (double x, double z)>();
            var moves = new List<Move>();
            double mapX = sapi.WorldManager.MapSizeX, mapZ = sapi.WorldManager.MapSizeZ;
            double radius = root.Config.StorySearchRadius;
            if (!(radius >= MinSearchRadius && radius <= MaxSearchRadius))
            {
                double used = double.IsFinite(radius) && radius > 0 ? Math.Clamp(radius, MinSearchRadius, MaxSearchRadius) : DefaultSearchRadius;
                log.Warning("StorySearchRadius {0} is outside {1}..{2} blocks; using {3}.", radius, MinSearchRadius, MaxSearchRadius, used);
                radius = used;
            }
            var sites = new StorySites(model, mapX, mapZ, p.SpawnX, p.SpawnZ, radius);

            // 5 November 2026: on a small Earth with the whole GLO-90 store on the machine the searches (thousands of sites
            // over up to ±12,000 blocks around each mirror image: hundreds of 1° squares at 1:400) decoded tiles again and
            // again through the 24-tile cache, and a new 1:400 world didn't open within minutes. They now read the included
            // heights (this thread only; FineElevation.BuiltInOnly), as the random start's catalogue does.
            bool ownHeights = FineElevation.BuiltInOnly;
            FineElevation.BuiltInOnly = true;
            try
            {
            foreach (var s in scfg.Structures)
            {
                var loc = story.Structures.Get(s.Code);
                if (loc == null || !oldPos.TryGetValue(s.Code, out var old)) continue;

                (double x, double z) parentOld = (ax, az), parentNew = (p.SpawnX, p.SpawnZ);
                if (!string.IsNullOrEmpty(s.DependsOnStructure) && s.DependsOnStructure != "spawn"
                    && oldPos.TryGetValue(s.DependsOnStructure, out var po) && newPos.TryGetValue(s.DependsOnStructure, out var pn))
                {
                    parentOld = po;
                    parentNew = pn;
                }
                double vx = old.x - parentOld.x, vz = old.z - parentOld.z;
                double fromSpawn = Math.Sqrt(Math.Pow(old.x - ax, 2) + Math.Pow(old.z - az, 2));

                var schematic = SchematicRef?.Invoke(s);
                Kind kind;
                int r, relief = 0;
                double halfX = 0, halfZ = 0;
                if (s.Placement == EnumStructurePlacement.Underground)
                {
                    kind = Kind.Underground;
                    r = Math.Max(48, Math.Max(loc.LandformRadius, 32));
                }
                else if (schematic == null)
                {
                    log.Warning("Story location {0}: its building's size is unknown; it stays at vanilla's x={1} z={2}.", s.Code, loc.CenterPos.X, loc.CenterPos.Z);
                    newPos[s.Code] = old;
                    continue;
                }
                else
                {
                    halfX = schematic.SizeX / 2.0;
                    halfZ = schematic.SizeZ / 2.0;
                    r = Math.Max(24, (int)Math.Ceiling(Math.Sqrt(halfX * halfX + halfZ * halfZ) + PadMargin));
                    relief = Relief(schematic);
                    // the devastation area's blight reaches far beyond its building: it is best on whatever land vanilla chose
                    kind = s.GenerationRadius > 0 ? Kind.Dry : relief >= HillRelief ? Kind.Hill : Kind.FlatLocal;
                }

                var best = sites.Find(kind, r, relief, old.x, old.z, parentNew.x, parentNew.z, vx, vz, fromSpawn);
                if (best == null)
                {
                    log.Warning("No suitable land found for story location {0}; it stays at x={1} z={2}. Use /wgen story setpos {0} to move it.", s.Code, loc.CenterPos.X, loc.CenterPos.Z);
                    newPos[s.Code] = old;
                    continue;
                }
                kind = best.Kind;
                if (best.Far) log.Notification("Story location {0}: no land for it within {1:0} blocks of vanilla's distances; it goes to land farther off.", s.Code, 4 * radius);

                // the pad's height from the world's own ground (full GLO-90 where the world has it), not the search's
                double meanTop = GroundMean(model, best.X, best.Z, r, ownHeights);
                int dx = (int)Math.Round(best.X) - loc.CenterPos.X, dz = (int)Math.Round(best.Z) - loc.CenterPos.Z;
                int nx = loc.CenterPos.X + dx, nz = loc.CenterPos.Z + dz;
                newPos[s.Code] = (nx, nz);
                sites.Take(nx, nz, r);
                FlatZoneData zone = null;
                if (kind != Kind.Underground)
                {
                    int target = Math.Max(model.SeaLevel + 1, (int)Math.Round(meanTop));
                    // the pad follows the building's box, which vanilla rebuilds from the centre at every start:
                    // X1 = centre - SizeX/2 (integer), X2 = X1 + SizeX
                    double bx = nx - schematic.SizeX / 2 + halfX, bz = nz - schematic.SizeZ / 2 + halfZ;
                    zone = new FlatZoneData { Code = s.Code, X = bx, Z = bz, HalfX = halfX, HalfZ = halfZ,
                        Radius = PadMargin, Blend = PadBlend(halfX, halfZ), TargetTop = target };
                }
                moves.Add(new Move { Loc = loc, Code = s.Code, Dx = dx, Dz = dz, Kind = kind, Zone = zone, MeanTop = meanTop,
                    FromParent = Math.Sqrt(Math.Pow(nx - parentNew.x, 2) + Math.Pow(nz - parentNew.z, 2)), VanillaFromSpawn = fromSpawn });
            }
            }
            finally
            {
                FineElevation.BuiltInOnly = ownHeights;
            }

            // every location planned: apply the moves
            foreach (var m in moves)
            {
                var loc = m.Loc;
                // CenterPos is shared with vanilla's forced landform/climate entries, so they move along
                loc.CenterPos.X += m.Dx;
                loc.CenterPos.Z += m.Dz;
                var c = loc.Location;
                if (c != null) loc.Location = new Cuboidi(c.X1 + m.Dx, c.Y1, c.Z1 + m.Dz, c.X2 + m.Dx, c.Y2, c.Z2 + m.Dz);
                if (m.Zone != null)
                {
                    var zone = m.Zone;
                    p.Zones.Add(zone);
                    model.FlatZones.Add(zone.ToZone());
                }
                var g = model.Geometry.ToGeo(loc.CenterPos.X, loc.CenterPos.Z);
                log.Notification("Earth Map: story location {0} at {1} (x={2} z={3}), ground y={4:0} ({5}), {6:0} blocks from its parent, {7:0} from spawn (vanilla {8:0})",
                    m.Code, Coordinates.FormatLatLon(g.Lat, g.Lon), loc.CenterPos.X, loc.CenterPos.Z, m.MeanTop, m.Kind, m.FromParent,
                    Math.Sqrt(Math.Pow(loc.CenterPos.X - p.SpawnX, 2) + Math.Pow(loc.CenterPos.Z - p.SpawnZ, 2)), m.VanillaFromSpawn);
            }
            if (moves.Exists(m => m.Zone != null)) model.FlatZonesAdded();
            if (moves.Count > 0) story.StoryStructureInstancesDirty = true;
        }

        static double PadBlend(double halfX, double halfZ) => Math.Clamp(0.6 * Math.Max(halfX, halfZ), MinPadBlend, MaxPadBlend);

        /// <summary>How high a schematic's blocks stand above its edges (90th percentile of the column tops minus the
        /// edges' median): about 47 for Tobias' cave, which is a hill, 17 or less for the other buildings.</summary>
        static int Relief(BlockSchematic sc)
        {
            var top = new Dictionary<int, int>();
            int n = Math.Min(sc.Indices.Count, sc.BlockIds.Count);
            for (int i = 0; i < n; i++)
            {
                if (!sc.BlockCodes.TryGetValue(sc.BlockIds[i], out var code) || code == null) continue;
                if (code.Path == "air" || code.Path.StartsWith("meta-")) continue;
                uint idx = sc.Indices[i];
                int x = (int)(idx & 0x3ff), z = (int)((idx >> 10) & 0x3ff), y = (int)((idx >> 20) & 0x3ff);
                int key = z * 1024 + x;
                if (!top.TryGetValue(key, out int t) || y > t) top[key] = y;
            }
            if (top.Count == 0) return 0;
            var all = top.Values.OrderBy(v => v).ToList();
            var edges = top.Where(kv => kv.Key % 1024 == 0 || kv.Key / 1024 == 0 || kv.Key % 1024 == sc.SizeX - 1 || kv.Key / 1024 == sc.SizeZ - 1)
                .Select(kv => kv.Value).OrderBy(v => v).ToList();
            int edge = edges.Count > 0 ? edges[edges.Count / 2] : 0;
            return all[9 * all.Count / 10] - edge;
        }

        /// <summary>
        /// Every start, after vanilla reset them: each story building with an Earth site stands on that site's ground.
        /// Vanilla puts "surface" buildings at sea level (on its forced flat landform) and otherwise reads the height in
        /// whichever chunk generates first, which can be off the levelled pad. Surface buildings keep vanilla's relation
        /// to the ground (one block below the pad's top, as on the old sea-level sites), so older worlds keep the
        /// heights they had.
        /// </summary>
        internal static void ApplyHeights(ICoreServerAPI sapi, EarthRoot root)
        {
            var zones = root.Params?.Zones;
            if (zones == null || zones.Count == 0) return;
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>();
            var scfg = story?.Structures == null ? null : ((IStoryStructureSystem)story).scfg;
            if (scfg?.Structures == null) return;
            foreach (var s in scfg.Structures)
            {
                var zone = zones.FirstOrDefault(z => z.Code == s.Code);
                var loc = story.Structures.Get(s.Code);
                if (zone == null || loc?.Location == null || !(SchematicRef?.Invoke(s) is BlockSchematicStructure sc)) continue;
                bool ruin = s.Placement == EnumStructurePlacement.SurfaceRuin && !s.UseWorldgenHeight;
                bool surface = s.Placement == EnumStructurePlacement.Surface && !s.UseWorldgenHeight;
                if (!ruin && !surface && !s.UseWorldgenHeight) continue;
                int h = zone.TargetTop;
                if (surface)
                {
                    h -= 1;
                    s.UseWorldgenHeight = true;
                }
                loc.WorldgenHeight = h;
                var c = loc.Location;
                c.Y1 = ruin ? h - sc.SizeY + sc.OffsetY : h + sc.OffsetY;
                c.Y2 = c.Y1 + sc.SizeY;
                story.StoryStructureInstancesDirty = true;
            }
        }

        /// <summary>Spawn and story locations for map markers: (x, z, isSpawn).</summary>
        internal static List<(double x, double z, bool spawn)> Markers(ICoreServerAPI sapi, EarthRoot root)
        {
            var list = new List<(double, double, bool)> { (root.Params.SpawnX, root.Params.SpawnZ, true) };
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>();
            if (story?.Structures != null)
            {
                foreach (var (_, loc) in story.Structures) list.Add((loc.CenterPos.X, loc.CenterPos.Z, false));
            }
            return list;
        }

        internal static string Describe(ICoreServerAPI sapi, EarthRoot root)
        {
            var sb = new StringBuilder();
            var model = root.Model;
            sb.AppendFormat(CultureInfo.InvariantCulture, "Spawn: {0} (x={1} z={2})", Coordinates.FormatLatLon(root.Params.SpawnLat, root.Params.SpawnLon), root.Params.SpawnX, root.Params.SpawnZ);
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>();
            if (story?.Structures == null) return sb.ToString();
            foreach (var (code, loc) in story.Structures)
            {
                var g = model.Geometry.ToGeo(loc.CenterPos.X, loc.CenterPos.Z);
                var zone = root.Params.Zones?.FirstOrDefault(zz => zz.Code == code);
                sb.AppendFormat(CultureInfo.InvariantCulture, "\n{0}: {1} (x={2} z={3}){4}", code, Coordinates.FormatLatLon(g.Lat, g.Lon), loc.CenterPos.X, loc.CenterPos.Z,
                    zone == null ? "" : zone.HalfX > 0
                        ? string.Format(CultureInfo.InvariantCulture, ", levelled to y={0} over {1:0}x{2:0} blocks", zone.TargetTop, 2 * (zone.HalfX + zone.Radius), 2 * (zone.HalfZ + zone.Radius))
                        : string.Format(CultureInfo.InvariantCulture, ", flattened to y={0} within {1:0} blocks", zone.TargetTop, zone.Radius));
            }
            return sb.ToString();
        }
    }
}
