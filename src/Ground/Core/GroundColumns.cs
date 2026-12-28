using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Loads ground rules and tiles, samples fields, and builds soil, cover, bedrock and basement columns.</summary>
    public sealed class GroundColumns
    {
        /// <summary>Rules version for new worlds; the shared file's conditions preserve saved worlds' earlier rules.</summary>
        public const int RulesVersion = 5;
        public const string RulesAsset = "earth:config/ground-rules-v1.json";
        /// <summary>The version of the shared rules file; rules 3 adds its own file.</summary>
        public const int BaseFileVersion = 2;

        static JsonDocument Parse(string json) => JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        public static List<(string Asset, string File, int Priority, bool Optional)> TileList(string rulesJson)
        {
            using var doc = Parse(rulesJson);
            if (!doc.RootElement.TryGetProperty("tiles", out var tiles)) return new();
            return tiles.EnumerateArray()
                .Select(t => (t.TryGetProperty("asset", out var a) ? a.GetString() : null, t.TryGetProperty("file", out var f) ? f.GetString() : null,
                              t.GetProperty("priority").GetInt32(), t.TryGetProperty("optional", out var o) && o.GetBoolean())).ToList();
        }

        /// <summary>Optional tiles of ground-rules-v1.json that were not found (their area falls back to lower-priority tiles).</summary>
        public List<string> MissingTiles { get; private set; } = new();
        /// <summary>Optional rules 3 tiles that were not found, reported separately from MissingTiles.</summary>
        public List<string> MissingRules3Tiles { get; private set; } = new();

        /// <summary>Loads the rules and every tile they list: assets through <paramref name="readAsset"/> (null for a missing
        /// asset), data-folder files through <paramref name="dataFile"/> (their full path; read lazily). Ground rules 3's file
        /// (<see cref="GroundRules3.Asset"/>) is read when the build has it; its tiles are all optional.</summary>
        public static GroundColumns Load(string rulesJson, Func<string, byte[]> readAsset, DepthCurve curve, long seed, Func<string, string> dataFile = null)
        {
            var data = new GroundData();
            var missing = AddTiles(data, rulesJson, readAsset, dataFile, allOptional: false);
            byte[] rules3Bytes = readAsset(GroundRules3.Asset);
            string rules3 = rules3Bytes == null ? null : Encoding.UTF8.GetString(rules3Bytes);
            var missing3 = rules3 == null ? new List<string>() : AddTiles(data, rules3, readAsset, dataFile, allOptional: true);
            return new GroundColumns(data, rulesJson, curve, seed, rules3) { MissingTiles = missing, MissingRules3Tiles = missing3 };
        }

        /// <summary>Adds a rules file's tiles to the stack; returns the optional ones that were not found (a missing tile that
        /// is not optional is refused).</summary>
        static List<string> AddTiles(GroundData data, string rulesJson, Func<string, byte[]> readAsset, Func<string, string> dataFile, bool allOptional)
        {
            var missing = new List<string>();
            foreach (var (asset, file, priority, optional) in TileList(rulesJson))
            {
                List<GroundTile> list = null;
                if (file != null)
                {
                    string path = dataFile?.Invoke(file);
                    if (path != null && File.Exists(path)) list = GroundTile.ReadAllFromFile(path);
                }
                else
                {
                    byte[] bytes = readAsset(asset);
                    if (bytes != null) list = GroundTile.ReadAll(bytes);
                }
                if (list == null)
                {
                    if (!optional && !allOptional) throw new FileNotFoundException("ground tile " + (asset ?? file) + " is missing");
                    missing.Add(asset ?? file);
                    continue;
                }
                foreach (var tile in list) data.Add(tile, priority);
            }
            return missing;
        }

        public readonly GroundData Data;
        public readonly DepthCurve Curve;
        /// <summary>A layer at least this thick keeps one block at any depth; thinner ones vanish where the curve gives them none.</summary>
        public readonly double MinLayerMetres;
        public readonly long Seed;
        /// <summary>Where the generator is switched on: west, south, east, north.</summary>
        public readonly double ExtentWest, ExtentSouth, ExtentEast, ExtentNorth;
        public string Fingerprint { get; }

        public readonly GroundMaterials MaterialTable;
        internal readonly GroundFrost Frost;
        public readonly GroundSoils Soils;
        internal readonly GroundFloors Floors;
        public readonly RecipeCover Recipes;
        /// <summary>The relief field's radius and weight, shared by every version (each moves its own covers).</summary>
        internal readonly GroundReliefRules Relief;
        internal readonly Bedrock Rock;
        /// <summary>Ground rules 3 (ground-rules-v3.json), null when the build has no such file: places of rules 3 then build
        /// as rules 2.</summary>
        public readonly GroundRules3 Rules3;
        readonly EventCover eventCover;
        readonly LayerWriter writer;
        /// <summary>Tools only: lay a rules 3 cover layer by layer as rules 1 and 2 do (every layer of at least
        /// minLayerMetres keeps a block), so a check reads the events' layers in real metres apart from the whole-column
        /// rounding, which hands a layer without a block to the one above it.</summary>
        internal bool LayerRounding;

        /// <summary>Material names in rules order; each has one or more candidate block codes, first that exists wins.</summary>
        public string[] Materials => MaterialTable.Names;
        public string[][] Candidates => MaterialTable.Candidates;
        public int Topsoil => MaterialTable.Topsoil;
        public int Peat => MaterialTable.Peat;
        public int BeachSand => MaterialTable.BeachSand;

        readonly HashSet<string> unknownNames = new(StringComparer.Ordinal);
        readonly Action<string, string> unknown;
        /// <summary>Source names the rules do not know, each reported once ("field:name"). A new map needs rule entries for its names.</summary>
        public event Action<string> UnknownName;

        /// <param name="curve">Metres to blocks for this world (<see cref="DepthCurve.For"/>).</param>
        /// <param name="rules3Json">ground-rules-v3.json, or null (no ground rules 3 in this build).</param>
        public GroundColumns(GroundData data, string rulesJson, DepthCurve curve, long seed, string rules3Json = null)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Seed = seed;
            Curve = curve;
            unknown = Unknown;
            using var doc = Parse(rulesJson);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != BaseFileVersion) throw new FormatException("ground rules version mismatch");
            var ext = root.GetProperty("extent");
            ExtentWest = ext[0].GetDouble(); ExtentSouth = ext[1].GetDouble(); ExtentEast = ext[2].GetDouble(); ExtentNorth = ext[3].GetDouble();
            MinLayerMetres = root.GetProperty("curve").GetProperty("minLayerMetres").GetDouble();

            MaterialTable = new GroundMaterials(root);
            Frost = new GroundFrost(root, MaterialTable);
            Soils = new GroundSoils(root);
            Floors = new GroundFloors(root, MaterialTable);
            Relief = new GroundReliefRules(root);
            Recipes = new RecipeCover(root, MaterialTable, Relief, Frost);
            Rock = new Bedrock(root, MaterialTable);
            writer = new LayerWriter(curve, MinLayerMetres, MaterialTable);
            if (rules3Json != null)
            {
                Rules3 = new GroundRules3(MaterialTable, Relief, rules3Json);
                foreach (var cls in Rules3.FloorClasses)
                    if (!Floors.HasClass(cls)) throw new KeyNotFoundException("ground rules 3: lakesSeas.floorNeeds names undefined seabed class '" + cls + "'");
                eventCover = new EventCover(Rules3, MaterialTable, Frost, curve, writer);
            }

            Fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(rulesJson))).Substring(0, 16);
        }

        void Unknown(string field, string name)
        {
            string key = field + ":" + name;
            bool added;
            lock (unknownNames) added = unknownNames.Add(key);
            if (added) UnknownName?.Invoke(key);
        }

        public bool Covers(double lat, double lon) => lon >= ExtentWest && lon < ExtentEast && lat >= ExtentSouth && lat < ExtentNorth;

        /// <summary>Whether the rules define a cover recipe of this name (ore layer rules check theirs against it).</summary>
        public bool HasRecipe(string name) => Recipes.HasRecipe(name);
        /// <summary>The relief section's radius (real m) for the mean ground around a place, 0 when the rules have none.</summary>
        public double ReliefRadiusMetres => Relief.RadiusMetres;
        /// <summary>The cover factor for a place's height above the mean ground (GroundRelief's neighbourhood norm).</summary>
        public double ReliefWeight(double relief) => Relief.Weight(relief);
        /// <summary>Each loose material that freezes below the active layer, with the material it becomes there.</summary>
        public IEnumerable<(int Material, int Frozen)> FrozenPairs() => Frost.Pairs();
        /// <summary>Natural topsoil fertility class (index into <see cref="GroundSoils.Fertility"/>), humus depth in metres, and whether it is peat.</summary>
        public (int Fertility, double Metres, bool Peat) SoilOf(in GroundSample s) => Soils.Of(s, unknown);

        /// <summary>The tile stack as a world of these ground rules reads it: rules 3 reads categories across tile edges where
        /// its rules say so (rules 4 also across ±180°, and log-coded numbers in their coding), rules 1-2 the stack as it was (frozen).</summary>
        public GroundData DataFor(int groundRules) => Rules3 != null && GroundColumnFacts.Events(groundRules) && Rules3.CategoriesAcrossTileEdges
            ? Data.SeamlessWith(GroundColumnFacts.AcrossDateLine(groundRules), GroundColumnFacts.CodedInterpolation(groundRules)) : Data;

        /// <summary>All fields at a position: tile stack first, then the rules' fallbacks.</summary>
        public GroundSample At(double lat, double lon) => At(lat, lon, GroundPlace.Unknown);

        /// <summary>All fields at a position, with what the game knows about the place (elevation, water, rivers), and the
        /// cover the world's ground rules give it.</summary>
        public GroundSample At(double lat, double lon, in GroundPlace place)
        {
            var data = DataFor(place.GroundRules);
            var s = new GroundSample { Lat = lat, Lon = lon, Clay = double.NaN, Ph = double.NaN, RegionalRock = place.RegionalRock, Arid = place.Arid, Shore = place.Surface is GroundSurface.Beach or GroundSurface.Water ? place.Shore : (byte)0, ShoreRiseBlocks = place.Surface == GroundSurface.Beach ? place.ShoreRiseBlocks : 0, ShoreRules = place.ShoreRules, Reach = place.Reach, GroundRules = place.GroundRules };
            if (data.TryCategory(GroundFields.Soil, lat, lon, Seed, out s.Soil, out s.SoilSource))
            {
                data.TryNumber(GroundFields.Clay, lat, lon, out s.Clay, out _);
                data.TryNumber(GroundFields.Ph, lat, lon, out s.Ph, out _);
            }
            // the cover: rules 3's events, or rules 1-2's recipes (frozen)
            if (Rules3 != null && GroundColumnFacts.Events(place.GroundRules))
            {
                s.Rules3 = true;
                s.CoverUnit = data.TryCategory(GroundFields.Cover, lat, lon, Seed, out string unit, out s.CoverSource) ? Rules3.UnitOf(unit, place, out s.CoastUnit) : null;
                if (s.CoverUnit == null) s.CoverSource = null;
                Rules3.Plan(new GroundContext(data, Seed, Rules3, lat, lon, place), ref s);
                // Soil rules 3: a river's flood leaves soil on the desert ground it covers, but dunes and sand sheets stay sand
                if (s.Arid && place.Floodplain && !GroundRules3.WindSand(s)) s.Arid = false;
            }
            else
            {
                Recipes.Choose(ref s, Data, Seed, place, unknown);
                if (s.Arid && place.Floodplain && !RecipeCover.WindSand(s.Cover)) s.Arid = false;
                Recipes.Thickness(ref s, Data, Seed, place);
                Recipes.ApplyRelief(ref s);
            }
            if (!data.TryNumber(GroundFields.Basement, lat, lon, out s.BasementMetres, out s.BasementSource)) s.BasementMetres = Rock.DefaultBasementMetres;
            if (data.TryCategory(GroundFields.Subcrop, lat, lon, Seed, out s.Subcrop, out s.SubcropSource))
                data.TryCategory(GroundFields.SubcropLith, lat, lon, Seed, out s.SubcropLith, out _);
            data.TryCategory(GroundFields.Seabed, lat, lon, Seed, out s.Seabed, out s.SeabedSource);
            if (s.Seabed == null && place.Surface == GroundSurface.Water)
            {
                string zone = s.Rules3 ? Rules3.FloorZoneAt(Floors, data, Seed, lat, lon, place, s) : Floors.ZoneAt(data, Seed, lat, lon, place, s.Soil);
                if (zone != null) { s.Seabed = zone; s.SeabedSource = "rule"; }
            }
            data.TryCategory(GroundFields.BasementRock, lat, lon, Seed, out s.BasementRock, out _);
            data.TryCategory(GroundFields.Province, lat, lon, Seed, out s.Province, out _);
            data.TryCategory(GroundFields.Era, lat, lon, Seed, out s.Era, out _);
            s.Frozen = Frost.Holds(data, Seed, lat, lon, place, s.Soil);
            return s;
        }

        /// <summary>Builds the column at a sample: the top, the cover, the bedrock and the basement.</summary>
        public void Build(in GroundSample s, GroundSurface surface, GroundColumn col)
        {
            col.Reset(surface, s.Cover);
            col.RockBelowHandOff = GroundColumnFacts.RockBelowHandOff(s.GroundRules);
            col.Cap = GroundColumnFacts.WideColumns(s.GroundRules) ? GroundColumn.Max : GroundColumn.FrozenMax;
            bool rules3 = s.Rules3 && Rules3 != null;
            // ground rules 3: each segment's event (the top's: soil, peat, the shore's or floor's water, the river)
            col.ev = !rules3 ? (byte)0 : GroundColumn.EventByte(surface switch { GroundSurface.Land => GroundEventKind.Soil, GroundSurface.RiverBed => GroundEventKind.Rivers, _ => GroundEventKind.LakesSeas });
            double q = Math.Max(0, s.QuaternaryMetres), basement = Math.Max(q + 1, s.BasementMetres);

            // 1. the top: soil on land, beach sand, the shore's material, or the floor substrate under water
            col.part = GroundPart.Top;
            col.source = surface switch { GroundSurface.Beach => "beach", GroundSurface.RiverBed => "riverbed", GroundSurface.Water => "seabed", _ => "soil" };
            double top;
            bool peatCover = false;
            if (surface == GroundSurface.Land)
            {
                // a cover whose top is peat (a peat recipe, or rules 3's youngest deposit) is the ground's surface itself
                peatCover = rules3 ? GroundRules3.PeatTop(s, Peat) : Recipes.LayersOf(s.Cover) is { Length: > 0 } recipeLayers && recipeLayers[0].Material == Peat;
                top = Soils.Lay(col, writer, s, Topsoil, Peat, peatCover, !rules3 || Rules3.SoilPeatTop, rules3 ? GroundColumn.EventByte(GroundEventKind.Peat) : (byte)0, unknown);
            }
            else top = Floors.Lay(col, writer, s, surface, ref q, Seed, unknown, rules3 ? Rules3.RiverBedOf(s.Reach) : null);

            // 2. the Quaternary cover
            col.part = GroundPart.Cover; col.source = s.Cover;
            if (rules3) eventCover.Lay(col, s, q, top, Seed, LayerRounding, peatCover);
            else Recipes.Lay(col, writer, s, q, top, Seed);

            // 3. and 4. the bedrock and the basement
            if (rules3) col.ev = GroundColumn.EventByte(GroundEventKind.Bedrock);
            Rock.Lay(col, writer, s, Math.Max(q, top), basement, Seed, unknown);
        }

        public string Describe(GroundColumn col)
        {
            var sb = new StringBuilder();
            int start = 0;
            double startMetres = 0;
            if (col.HandOff && col.Count == 0) return "no ground layers; regional rock from the top";
            for (int i = 0; i < col.Count; i++)
            {
                if (i > 0) sb.Append(" / ");
                string name = Materials[col.Material[i]];
                if (col.Material[i] == Topsoil && col.TopsoilFertility >= 0) name += "(" + GroundSoils.Fertility[col.TopsoilFertility] + ")";
                if (col.End[i] == int.MaxValue) sb.Append(string.Format(CultureInfo.InvariantCulture, "{0} from {1:0} m (block {2})", name, startMetres, start));
                else sb.Append(string.Format(CultureInfo.InvariantCulture, "{0} {1} blk ({2:0.#}-{3:0.#} m)", name, col.End[i] - start, startMetres, col.EndMetres[i]));
                start = col.End[i]; startMetres = col.EndMetres[i];
            }
            if (col.HandOff) sb.Append(string.Format(CultureInfo.InvariantCulture, " / regional rock from {0:0.#} m (block {1})", startMetres, start));
            if (col.CapMerges > 0) sb.Append(string.Format(CultureInfo.InvariantCulture, " ({0} merged at the {1}-layer cap)", col.CapMerges, col.Cap));
            return sb.ToString();
        }
    }
}
