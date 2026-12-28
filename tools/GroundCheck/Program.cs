using System.Globalization;
using EarthMap.Core;
using GroundCheck;

// GroundCheck: ground columns 3, phase 0 (docs/proposals/2026-11-19-ground-columns-3.md, section 6). Offline, read-only.
//   GroundCheck <repo root> place <lat> <lon> [river]         one column and why
//   GroundCheck <repo root> places [places.json]               the named places against their expectations
//   GroundCheck <repo root> invariants [step degrees]          rules that must always hold, and land shares, over the world
//   GroundCheck <repo root> maps <out folder> [step degrees]   world maps of the ground (PNG)
//   GroundCheck <repo root> layers [step degrees] --built       how many layers columns hold (EA-0269), regional rock mapped or not
//   GroundCheck <repo root> reference <reference.csv> <out folder> [max points]   scores against measured columns
//   GroundCheck <repo root> peat <west> <south> <east> <north> <step degrees>   rules 3's peat at the top against GLWD's share
//   GroundCheck <repo root> share <field> <value> <west> <south> <east> <north> <cell degrees> <samples per side> <out.bin>
//     a category's share per cell, as the game samples the field ("ESHR" grid; tools/ground/bake_share.py packs it)
//   GroundCheck <repo root> reach <class> <spawns> <top blocks> <step m> <max m> --built   the materials census: from random
//     dry-land spawns, how far to the nearest column with the class within its top blocks as built
//   GroundCheck <repo root> heights <out.bin> <west> <south> <east> <north> <step degrees>   GLO-90 heights on a grid, for
//     the bakes (tools/ground/bake_shoreline.py): "EHGT", west, north, step (doubles), columns, rows (ints), then int16 metres
//     by rows from the north, -32768 where the store has no tile
// Options anywhere: --preset 1:10|1:25|1:100 (default 1:10), --data <VintagestoryData/ModData/earth>, --rules <ground rules version>,
//   --half calibration|validation (reference: one half of the 1° blocks, alternating),
//   --built (score the columns as built in blocks, read back to metres on the world's curve; default: the layers' real metres),
//   --ground-extra <folder> (data-folder ground files looked for there first: drafts of new sets)
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var rest = new List<string>();
string preset = "1:10", dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VintagestoryData", "ModData", "earth");
int rules = EarthMap.Core.GroundColumns.RulesVersion;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--preset") preset = args[++i];
    else if (args[i] == "--data") dataFolder = args[++i];
    else if (args[i] == "--rules") rules = int.Parse(args[++i]);
    else if (args[i] == "--built") World.Built = true;
    else if (args[i] == "--ground-extra") World.GroundExtra = args[++i];
    else if (args[i] == "--half") Reference.Half = args[++i] is "calibration" or "validation" ? args[i] : throw new ArgumentException("--half calibration|validation");
    else rest.Add(args[i]);
}
if (rest.Count < 2) { Console.Error.WriteLine("usage: GroundCheck <repo root> place|places|invariants|floors|maps|reference ..."); return 2; }
string root = rest[0], mode = rest[1];
var sw = System.Diagnostics.Stopwatch.StartNew();
World.WithTerrain = mode == "floors" || mode == "place" && rest.Count > 4 && rest[4] is "sea" or "lake";   // the sea and lakes from Earth's terrain
var world = new World(root, dataFolder, preset, rules);
Console.WriteLine($"GroundCheck {mode}: preset {preset}, ground rules {rules}{(World.Built ? ", as built in blocks" : "")}, data {dataFolder}; missing tiles: {(world.Model.MissingTiles.Count == 0 ? "none" : string.Join(", ", world.Model.MissingTiles))}" +
                  (world.Model.MissingRules3Tiles.Count == 0 ? "" : "; rules 3 tiles missing: " + string.Join(", ", world.Model.MissingRules3Tiles)));
int code = mode switch
{
    "place" => Explain.Run(world, double.Parse(rest[2]), double.Parse(rest[3]), rest.Count > 4 ? rest[4] : null),
    "places" => Places.Run(world, rest.Count > 2 ? rest[2] : Path.Combine(AppContext.BaseDirectory, "places.json")),
    "invariants" => Invariants.Run(world, rest.Count > 2 ? double.Parse(rest[2]) : 0.25),
    "layers" => Layers.Run(world, rest.Count > 2 ? double.Parse(rest[2]) : 0.25),
    "floors" => Floors.Run(world, rest.Count > 2 ? double.Parse(rest[2]) : 0.1, rest.Count > 3 ? double.Parse(rest[3]) : 5),
    "maps" => Maps.Run(world, rest[2], rest.Count > 3 ? double.Parse(rest[3]) : 0.1),
    "reference" => Reference.Run(world, rest[2], rest[3], rest.Count > 4 ? int.Parse(rest[4]) : 40000),
    "peat" => PeatShare.Run(world, double.Parse(rest[2]), double.Parse(rest[3]), double.Parse(rest[4]), double.Parse(rest[5]), double.Parse(rest[6])),
    "share" => CategoryShare.Run(world, rest[2], rest[3], double.Parse(rest[4]), double.Parse(rest[5]), double.Parse(rest[6]), double.Parse(rest[7]), double.Parse(rest[8]), int.Parse(rest[9]), rest[10]),
    "reach" => Reach.Run(world, rest[2], int.Parse(rest[3]), int.Parse(rest[4]), double.Parse(rest[5]), double.Parse(rest[6])),
    "heights" => Heights.Run(world, rest[2], double.Parse(rest[3]), double.Parse(rest[4]), double.Parse(rest[5]), double.Parse(rest[6]), double.Parse(rest[7])),
    _ => -1,
};
if (code == -1) { Console.Error.WriteLine("unknown mode " + mode); return 2; }
Console.WriteLine($"done in {sw.Elapsed.TotalSeconds:0} s");
return code;

static class Explain
{
    /// <param name="kind">"river": dry land in a river's valley; "sea" or "lake": that floor, at Earth's terrain
    /// elevation; else dry land.</param>
    public static int Run(World w, double lat, double lon, string kind)
    {
        bool river = kind == "river";
        var place = kind is "sea" or "lake" ? w.FloorAt(lat, lon, w.Data.SampleTerrain(lat, lon).Elev, kind == "lake") : w.PlaceAt(lat, lon, true, river);
        var p = w.Build(lat, lon, place);
        if (p == null) { Console.WriteLine("no ground data here (sea or outside the maps)"); return 1; }
        var s = p.Sample;
        Console.WriteLine($"{lat:0.####}, {lon:0.####}: elevation {place.Elevation:0} m, relief {(place.HasRelief ? $"{place.Relief:0} m, slope {place.Slope:0.00}" : "unknown")}, " +
                          $"arid {place.Arid}, in flood {place.Floodplain}, river valley {river}");
        Console.WriteLine($"  kind of landscape: {Landscape.Kind(w, lat, lon, place, s.Frozen)}");
        Console.WriteLine($"  surface {place.SurfaceName}{(s.CoastUnit != null ? $", off land of GUM unit {s.CoastUnit}" : "")}");
        Console.WriteLine($"  soil {s.Soil} ({s.SoilSource}), cover unit {s.CoverUnit} ({s.CoverSource}), cover {s.Cover}, Quaternary {s.QuaternaryMetres:0.#} m ({s.QSource}{(s.QRule != null ? ", rule " + s.QRule : "")}), relief factor {s.ReliefFactor:0.00}");
        Console.WriteLine($"  frozen {s.Frozen}, era {s.Era}, province {s.Province}, basement {s.BasementRock}");
        Console.WriteLine($"  topsoil {(p.Fertility >= 0 ? EarthMap.Core.GroundSoils.Fertility[p.Fertility] : "none")}; cover {p.CoverMetres:0.#} m");
        Console.WriteLine($"  top down: {p.Describe(14)}");
        if (s.Rules3) Console.WriteLine($"  deposits, top down: {s.Plan}");
        else Console.WriteLine($"  recipe chosen by {(s.CoverRegion == null ? "the unit map" : "region " + s.CoverRegion)}");
        var col = p.Column;
        for (int i = 0, from = 0; i < col.Segments; from = col.SegEnd[i], i++)
        {
            string to = col.SegEnd[i] == int.MaxValue ? "..." : (col.SegEnd[i] - 1).ToString();
            string ev = col.SegEvent[i] > 0 ? ", " + GroundEvent.NameOf((GroundEventKind)(col.SegEvent[i] - 1)) : "";
            Console.WriteLine($"    blocks {from}-{to}: {w.Model.Materials[col.SegMaterial[i]]}, {GroundColumn.PartNames[(int)col.SegPart[i]]} of {col.SegSource[i]}{ev}");
        }
        return 0;
    }
}
