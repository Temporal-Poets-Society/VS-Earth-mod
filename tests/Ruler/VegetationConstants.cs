using System.Reflection;
using System.Reflection.Emit;

namespace EarthRuler;

static class VegetationConstants
{
    const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    static readonly (string Old, string New, object Expected)[] Named =
    {
        ("EarthMap.Core.TerrainModel.RiverBesideOutline", "EarthMap.Core.TerrainColumns.RiverBesideOutline", (byte)2),
        ("EarthMap.Core.TerrainModel.FlatShoreRelief", "EarthMap.Core.CoastLayer.FlatShoreRelief", 300.0),
        ("EarthMap.Core.ClimateSampler.LapsePerMetre", "EarthMap.Core.ClimateSampler.LapsePerMetre", .0065),
        ("EarthMap.Core.MountainEcology.IceSheetAsset", "EarthMap.Core.MountainEcology.IceSheetAsset", "earth:config/ground/global-glaciation.egts"),
        ("EarthMap.Core.SiteSoil.AlbeluvisolLightClay", "EarthMap.Core.SiteSoil.AlbeluvisolLightClay", 17.0),
        ("EarthMap.EarthTrees.TreeFloorSalt", "EarthMap.Core.RegionalTreePicker.TreeFloorSalt", 7301),
        ("EarthMap.EarthTrees.ShoreZoneSalt", "EarthMap.Core.RegionalTreePicker.ShoreZoneSalt", 7307),
        ("EarthMap.EarthTrees.OpenLandSalt", "EarthMap.Core.RegionalTreePicker.OpenLandSalt", 7311),
        ("EarthMap.EarthPlants.CellShift", "EarthMap.Core.RegionalPlantCatalog.CellShift", 3),
        ("EarthMap.Core.BotanicalRegions.CoastTolerance", "EarthMap.Core.BotanicalRegions.CoastTolerance", .08),
        ("EarthMap.Core.BotanicalRegions.LandFillDegrees", "EarthMap.Core.BotanicalRegions.LandFillDegrees", 5.0),
        ("EarthMap.Core.BotanicalRegions.WaterSearchDegrees", "EarthMap.Core.BotanicalRegions.WaterSearchDegrees", 2.0),
        ("EarthMap.Core.RegionalPlantCatalog.RulesVersion", "EarthMap.Core.RegionalPlantCatalog.RulesVersion", 1),
    };

    static string MethodName(string name)
    {
        name = System.Text.RegularExpressions.Regex.Replace(name, @"\|\d+_(\d+)$", "|*$1");
        return System.Text.RegularExpressions.Regex.Replace(name, @"b__\d+_(\d+)$", "b__*_$1");
    }

    static readonly (string New, string OldOwner, string OldMethod, object Expected)[] LiteralNames =
    {
        ("EarthMap.Core.ClimateSampler.HotDesertRain", "EarthMap.Core.ClimateSampler", "HotDesert", 70.0),
        ("EarthMap.Core.ClimateSampler.HotDesertWarm", "EarthMap.Core.ClimateSampler", "HotDesert", 15.0),
        ("EarthMap.Core.ClimateSampler.HotDesertDrySummer", "EarthMap.Core.ClimateSampler", "HotDesert", .25),
        ("EarthMap.Core.MountainEcology.DesertShrubFactor", "EarthMap.Core.MountainEcology", "PlantingSuitability", .05),
        ("EarthMap.Core.MountainEcology.DesertWetTreeFactor", "EarthMap.Core.MountainEcology", "PlantingSuitability", .15),
        ("EarthMap.Core.MountainEcology.DesertTreeFactor", "EarthMap.Core.MountainEcology", "PlantingSuitability", .02),
        ("EarthMap.Core.ForestFacts.FireSeedSalt", "EarthMap.Core.OpenLandField", ".ctor", 9157),
        ("EarthMap.Core.ForestFacts.OpenLandSeedSalt", "EarthMap.EarthModelBuilder", "Ecology", 2318),
        ("EarthMap.Core.ForestFacts.FireRiverMinimumHalfWidth", "EarthMap.Core.OpenLandField", "<RiverCrossings>g__Step|79_0", .5),
        ("EarthMap.Core.MarineEcology.MinimumWarmMonth", "EarthMap.Core.MarineEcology", "CoralHabitat", 20.0),
        ("EarthMap.Core.MarineEcology.MinimumMean", "EarthMap.Core.MarineEcology", "CoralHabitat", 18.0),
        ("EarthMap.Core.AlpineSurfaceFacts.ChunkCentre", "EarthMap.AlpineSurfacePass+SurfaceChunk", ".ctor", 16),
        ("EarthMap.Core.AlpineSurfaceFacts.SoilPocketSalt", "EarthMap.AlpineSurfacePass", "", 31),
    };

    /// <summary>(SU-0013 V, target.md 20.5 rows 65, 66 and 72, 20.7 "Unification commits allow only the named
    /// callers/helpers") the three helpers V's unifications may extract, exactly by owner and name: a call of one is read as
    /// the helper's own instructions at the call site, so a faithful extraction keeps every pinned literal's count and order,
    /// and one that changes, drops or adds a literal fails as before. (SU-0013 N-D, target.md 21.2) N's AridDry, the arid
    /// test ApplyRiver, DriesOut and OutlineRiver share, is read the same way. No other method is expanded.</summary>
    static readonly string[] Spliced = { "EarthMap.Core.RegionalTreePicker.TemperatureDistance", "EarthMap.Core.OpenLandField.SummerDrynessAt",
        "EarthMap.Core.AlpineSurfaceFacts.SnowLine", "EarthMap.Core.TerrainModel.AridDry" };

    static IEnumerable<(OpCode Op, object Operand)> Expanded(MethodBase method)
    {
        foreach (var instruction in Vegetation.Instructions(method))
        {
            if (instruction.Operand is MethodInfo called && called.DeclaringType != null
                && Spliced.Contains(called.DeclaringType.FullName + "." + called.Name, StringComparer.Ordinal))
                foreach (var inner in Vegetation.Instructions(called)) yield return inner;
            else yield return instruction;
        }
    }

    // (review of V-Unify-Snow, P2) what each caller hands SnowLine: the four instructions before the call, with fields,
    // methods and local slots named. Level B's chunks never reach a snow line and level A does not run this pass, so a
    // changed rain argument at either call is caught here. Pinned by throwing only; it adds no measure line.
    static readonly (string Type, string Method, int Parameters, string Window)[] SnowCalls =
    {
        ("EarthMap.AlpineSurfacePass+SurfaceChunk", ".ctor", 2, "ldarg.0; ldarg.0; ldflda SurfaceChunk.Climate; ldfld ClimateSample.Rain"),
        ("EarthMap.AlpineSurfacePass", "Column", 3, "ldfld <>c__DisplayClass11_0.s; ldfld SurfaceChunk.SnowLine; br.s 07; ldloc.s 6"),
    };

    static List<string> Window(MethodBase method, string callee, int size)
    {
        byte[] bytes = method.GetMethodBody()?.GetILAsByteArray() ?? throw new InvalidOperationException("no body: " + method);
        var ops = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode))
            .Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => unchecked((ushort)op.Value));
        var seen = new List<string>(); var windows = new List<string>();
        for (int i = 0; i < bytes.Length;)
        {
            ushort code = bytes[i++]; if (code == 0xfe) code = (ushort)(0xfe00 | bytes[i++]);
            var op = ops[code];
            int width = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, i),
                _ => 4,
            };
            string text = op.Name;
            if (op.OperandType == OperandType.InlineField)
            {
                var f = method.Module.ResolveField(BitConverter.ToInt32(bytes, i), method.DeclaringType.GetGenericArguments(), null);
                text += " " + f.DeclaringType.Name + "." + f.Name;
            }
            else if (op.OperandType == OperandType.InlineMethod)
            {
                var m = method.Module.ResolveMethod(BitConverter.ToInt32(bytes, i), method.DeclaringType.GetGenericArguments(), null);
                if (m.DeclaringType.FullName + "." + m.Name == callee) windows.Add(string.Join("; ", seen.Skip(Math.Max(0, seen.Count - size))));
                text += " " + m.DeclaringType.Name + "." + m.Name;
            }
            else if (op.OperandType == OperandType.ShortInlineVar) text += " " + bytes[i];
            else if (op.OperandType == OperandType.InlineVar) text += " " + BitConverter.ToUInt16(bytes, i);
            else if (width > 0 && op.OperandType != OperandType.InlineSwitch) text += " " + Convert.ToHexString(bytes, i, width);
            seen.Add(text);
            i += width;
        }
        return windows;
    }

    static FieldInfo Field(Assembly asm, string path)
    {
        int dot = path.LastIndexOf('.');
        var type = asm.GetType(path[..dot]);
        return type == null ? null : type.GetField(path[(dot + 1)..], Members);
    }

    /// <summary>Every row that no longer fits, not only the first (EA-0450): a stale list is brought up to date in one go.</summary>
    public static void Check(Assembly asm, List<string> lines, Func<object, string> canonical)
    {
        var misfits = new List<string>();
        foreach (var row in LiteralNames)
        {
            // (SU-0013 V-R-Final) named since V-Numbers: the const itself, no longer the inline literal of OldOwner/OldMethod
            var field = Field(asm, row.New);
            if (field is not { IsLiteral: true }) { misfits.Add((field == null ? "missing literal name map " : "not a const: ") + row.New); continue; }
            object value = field.GetRawConstantValue();
            if (canonical(value) != canonical(row.Expected)) misfits.Add("changed constant " + row.New + ": " + canonical(value) + ", expected " + canonical(row.Expected));
            lines.Add("constant " + row.New + "=" + canonical(value));
        }
        foreach (var row in Named)
        {
            // (SU-0013 V-R-Final) V's owners only: the new field, and a moved one gone from its old owner; the two terrain
            // aliases are retained by 20.2, so both of theirs must exist.
            var old = Field(asm, row.Old); var replacement = Field(asm, row.New);
            bool alias = row.Old.EndsWith(".RiverBesideOutline", StringComparison.Ordinal) || row.Old.EndsWith(".FlatShoreRelief", StringComparison.Ordinal);
            if (replacement == null || (alias ? old == null : row.Old != row.New && old != null))
            {
                misfits.Add("constant name map " + row.Old + ": " + (replacement == null ? row.New + " is missing" : alias ? "the alias is gone" : "the old owner still has it"));
                continue;
            }
            var choices = new[] { old, replacement }.Where(f => f != null).Distinct().ToArray();
            if (choices.FirstOrDefault(f => !f.IsLiteral || canonical(f.GetRawConstantValue()) != canonical(row.Expected)) is { } changed) { misfits.Add("changed constant " + changed.DeclaringType + "." + changed.Name); continue; }
            lines.Add("constant " + row.Old + "=" + canonical((replacement ?? old).GetRawConstantValue()));
        }
        var sequences = new SortedDictionary<string, (string[] Values, HashSet<string> Selected)>(StringComparer.Ordinal);
        foreach (string row in Expected.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = System.Text.RegularExpressions.Regex.Match(row.TrimEnd('\r'), @"^(.*)\|(EarthMap\.[^|]+)\|(.*)\|(\d+)\|([^|]+)\|(\d+)$");
            if (!match.Success) throw new InvalidOperationException("invalid literal row " + row);
            var parts = match.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).Select(g => g.Value).ToArray();
            var type = asm.GetType(parts[1]);
            var methods = type == null ? Array.Empty<MethodBase>() : type.GetMethods(Members).Cast<MethodBase>().Concat(type.GetConstructors(Members)).Where(m => MethodName(m.Name) == MethodName(parts[2])).ToArray();
            int parameters = int.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture);
            if (methods.Count(m => m.GetParameters().Length == parameters) != 1)
            {
                misfits.Add("no such method " + parts[0] + ": " + parts[1] + "." + parts[2] + " with " + parts[3] + " parameters, found with " + (methods.Length == 0 ? "none of that name" : string.Join(" and ", methods.Select(m => m.GetParameters().Length))));
                continue;
            }
            var method = methods.Single(m => m.GetParameters().Length == parameters);
            var literals = Expanded(method).Where(i => i.Operand is double or float or int or long or string)
                .Where(i => i.Op.Name.StartsWith("ldc.", StringComparison.Ordinal) || i.Op.Name == "ldstr")
                .Select(i => canonical(i.Operand)).ToArray();
            string key = parts[1] + "." + parts[2] + "/" + parts[3];
            if (!sequences.TryGetValue(key, out var sequence)) sequences.Add(key, sequence = (literals, new HashSet<string>(StringComparer.Ordinal)));
            sequence.Selected.Add(parts[4]);
            int count = literals.Count(value => value == parts[4]);
            if (count != int.Parse(parts[5], System.Globalization.CultureInfo.InvariantCulture))
                misfits.Add("changed literal " + parts[0] + ": " + parts[4] + ", expected " + parts[5] + " occurrences, found " + count);
            lines.Add("constant " + parts[0] + "=" + parts[4] + " occurrences " + count);
        }
        foreach (var call in SnowCalls)
        {
            var type = asm.GetType(call.Type, true);
            var method = type.GetMethods(Members).Cast<MethodBase>().Concat(type.GetConstructors(Members))
                .Single(m => m.Name == call.Method && m.GetParameters().Length == call.Parameters);
            var found = Window(method, "EarthMap.Core.AlpineSurfaceFacts.SnowLine", 4);
            if (found.Count != 1 || found[0] != call.Window)
                misfits.Add("SnowLine call in " + call.Type + "." + call.Method + " changed: " + string.Join(" | ", found));
        }
        if (misfits.Count != 0) throw new InvalidOperationException(misfits.Count + " of the constants' rows no longer fit:\n  " + string.Join("\n  ", misfits));
        foreach (var (key, sequence) in sequences)
            lines.Add("constant-order " + key + "=" + string.Join(" ", sequence.Values.Where(sequence.Selected.Contains)));
    }

    // Literal values read from the base DLL; naming a const must retain these consumer values. (EA-0450, 27 December 2026) brought up to date with
    // the code since 10 December, each number followed to its new home: 0 occurrences of the lapse mean that the reader calls ClimateSampler.Lapse
    // (3f3c6263) and holds no copy; the open land's samples read their columns in LandSamples (8b61cbe8), /earth forest reads FireInputsOfCell
    // (6eabb4c6), a tree's chunk is TreeSites.Chunk and a plant's cell PlantSites (1e242f5f), EvalEarth has anyStand (2df79512).
    const string Expected = """
row488.NaturalFire.BurnAt.0|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FE0000000000000|2
row488.NaturalFire.BurnAt.1|EarthMap.Core.NaturalFire|BurnAt|2|i32:16|3
row488.NaturalFire.BurnAt.2|EarthMap.Core.NaturalFire|BurnAt|2|i32:4|12
row488.NaturalFire.BurnAt.3|EarthMap.Core.NaturalFire|BurnAt|2|i32:32|1
row488.NaturalFire.BurnAt.4|EarthMap.Core.NaturalFire|BurnAt|2|i32:0|8
row488.NaturalFire.BurnAt.5|EarthMap.Core.NaturalFire|BurnAt|2|i32:1|9
row488.NaturalFire.BurnAt.6|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FF0000000000000|4
row488.NaturalFire.BurnAt.7|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FE3333333333333|1
row488.NaturalFire.BurnAt.8|EarthMap.Core.NaturalFire|BurnAt|2|f64:4000000000000000|2
row488.NaturalFire.BurnAt.9|EarthMap.Core.NaturalFire|BurnAt|2|i32:7471|1
row488.NaturalFire.BurnAt.10|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FD0000000000000|1
row488.NaturalFire.BurnAt.11|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FC999999999999A|2
row488.NaturalFire.BurnAt.12|EarthMap.Core.NaturalFire|BurnAt|2|i32:7473|1
row488.NaturalFire.BurnAt.13|EarthMap.Core.NaturalFire|BurnAt|2|i32:-1|1
row488.NaturalFire.BurnAt.14|EarthMap.Core.NaturalFire|BurnAt|2|f64:0000000000000000|2
row488.NaturalFire.BurnAt.15|EarthMap.Core.NaturalFire|BurnAt|2|f64:BFF0000000000000|2
row488.NaturalFire.BurnAt.16|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FE6666666666666|1
row488.NaturalFire.BurnAt.17|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FF3333333333333|2
row488.NaturalFire.BurnAt.18|EarthMap.Core.NaturalFire|BurnAt|2|i32:7477|1
row488.NaturalFire.BurnAt.19|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FD3333333333333|1
row488.NaturalFire.BurnAt.20|EarthMap.Core.NaturalFire|BurnAt|2|f64:3FDEB851EB851EB8|2
row488.NaturalFire.BurnAt.21|EarthMap.Core.NaturalFire|BurnAt|2|i32:7479|1
row488.NaturalFire.BurnAt.22|EarthMap.Core.NaturalFire|BurnAt|2|f64:FFF8000000000000|2
row488.NaturalFire.IslandQuantile.0|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:8192|1
row488.NaturalFire.IslandQuantile.1|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:53|1
row488.NaturalFire.IslandQuantile.2|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:0|1
row488.NaturalFire.IslandQuantile.3|EarthMap.Core.NaturalFire|IslandQuantile|0|f64:3FE6666666666666|1
row488.NaturalFire.IslandQuantile.4|EarthMap.Core.NaturalFire|IslandQuantile|0|f64:40A7700000000000|4
row488.NaturalFire.IslandQuantile.5|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:3|2
row488.NaturalFire.IslandQuantile.6|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:7477|1
row488.NaturalFire.IslandQuantile.7|EarthMap.Core.NaturalFire|IslandQuantile|0|f64:3FD3333333333333|1
row488.NaturalFire.IslandQuantile.8|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:7479|1
row488.NaturalFire.IslandQuantile.9|EarthMap.Core.NaturalFire|IslandQuantile|0|i32:1|2
row488.NaturalFire.IslandQuantile.10|EarthMap.Core.NaturalFire|IslandQuantile|0|f64:3FB999999999999A|1
row488.NaturalFire.H.0|EarthMap.Core.NaturalFire|H|3|i32:7301|1
row488.NaturalFire.Compute.0|EarthMap.Core.NaturalFire|Compute|2|i32:4096|1
row488.NaturalFire.Compute.1|EarthMap.Core.NaturalFire|Compute|2|f32:FFC00000|1
row488.NaturalFire.Compute.2|EarthMap.Core.NaturalFire|Compute|2|f32:BF800000|1
row488.NaturalFire.Compute.3|EarthMap.Core.NaturalFire|Compute|2|i32:64|4
row488.NaturalFire.Compute.4|EarthMap.Core.NaturalFire|Compute|2|f32:00000000|2
row488.NaturalFire.Compute.5|EarthMap.Core.NaturalFire|Compute|2|f64:4008000000000000|3
row488.NaturalFire.Compute.6|EarthMap.Core.NaturalFire|Compute|2|f64:4000000000000000|1
row488.NaturalFire.Compute.7|EarthMap.Core.NaturalFire|Compute|2|f64:3FE0000000000000|1
row488.NaturalFire.Compute.8|EarthMap.Core.NaturalFire|Compute|2|f32:42200000|1
row488.NaturalFire.Compute.9|EarthMap.Core.NaturalFire|Compute|2|i32:0|1
row488.NaturalFire.Compute.10|EarthMap.Core.NaturalFire|Compute|2|i32:1|3
row488.NaturalFire.Spread.0|EarthMap.Core.NaturalFire|Spread|6|i32:1|6
row488.NaturalFire.Spread.1|EarthMap.Core.NaturalFire|Spread|6|f64:4044000000000000|1
row488.NaturalFire.Spread.2|EarthMap.Core.NaturalFire|Spread|6|f64:4008000000000000|2
row488.NaturalFire.Spread.3|EarthMap.Core.NaturalFire|Spread|6|f64:3E112E0BE826D695|1
row488.NaturalFire.Spread.4|EarthMap.Core.NaturalFire|Spread|6|i32:2|2
row488.NaturalFire.Spread.5|EarthMap.Core.NaturalFire|Spread|6|f64:C000000000000000|1
row488.NaturalFire.Spread.6|EarthMap.Core.NaturalFire|Spread|6|i32:6|1
row488.NaturalFire.Spread.7|EarthMap.Core.NaturalFire|Spread|6|f64:41DFFFFFFFC00000|1
row488.NaturalFire.Spread.8|EarthMap.Core.NaturalFire|Spread|6|i32:8|1
row488.NaturalFire.Spread.9|EarthMap.Core.NaturalFire|Spread|6|f64:3FD3333333333333|1
row488.NaturalFire.Spread.10|EarthMap.Core.NaturalFire|Spread|6|f64:0000000000000000|5
row488.NaturalFire.Spread.11|EarthMap.Core.NaturalFire|Spread|6|f64:4000000000000000|1
row488.NaturalFire.Spread.12|EarthMap.Core.NaturalFire|Spread|6|i32:3|1
row488.NaturalFire.Spread.13|EarthMap.Core.NaturalFire|Spread|6|f64:3FF0000000000000|8
row488.NaturalFire.Spread.14|EarthMap.Core.NaturalFire|Spread|6|f64:4041800000000000|1
row488.NaturalFire.Spread.15|EarthMap.Core.NaturalFire|Spread|6|f64:400921FB54442D18|3
row488.NaturalFire.Spread.16|EarthMap.Core.NaturalFire|Spread|6|f64:4066800000000000|1
row488.NaturalFire.Spread.17|EarthMap.Core.NaturalFire|Spread|6|f64:3FF999999999999A|1
row488.NaturalFire.Spread.18|EarthMap.Core.NaturalFire|Spread|6|f64:4003333333333333|1
row488.NaturalFire.Spread.19|EarthMap.Core.NaturalFire|Spread|6|i32:7|1
row488.NaturalFire.Spread.20|EarthMap.Core.NaturalFire|Spread|6|f64:404E000000000000|1
row488.NaturalFire.Spread.21|EarthMap.Core.NaturalFire|Spread|6|f64:4010000000000000|1
row488.NaturalFire.Spread.22|EarthMap.Core.NaturalFire|Spread|6|i32:4|1
row488.NaturalFire.Spread.23|EarthMap.Core.NaturalFire|Spread|6|f64:408F400000000000|2
row488.NaturalFire.Spread.24|EarthMap.Core.NaturalFire|Spread|6|i32:5|1
row488.NaturalFire.Spread.25|EarthMap.Core.NaturalFire|Spread|6|i32:0|3
row488.NaturalFire.Spread.26|EarthMap.Core.NaturalFire|Spread|6|f64:3F9EB851EB851EB8|1
row488.NaturalFire.Spread.27|EarthMap.Core.NaturalFire|Spread|6|f64:C018000000000000|1
row488.NaturalFire.Spread.28|EarthMap.Core.NaturalFire|Spread|6|f64:3FD999999999999A|2
row488.NaturalFire.Spread.29|EarthMap.Core.NaturalFire|Spread|6|f64:4004000000000000|2
row488.NaturalFire.Spread.30|EarthMap.Core.NaturalFire|Spread|6|f64:3FE0000000000000|2
row488.NaturalFire.Spread.31|EarthMap.Core.NaturalFire|Spread|6|i32:911|1
row488.NaturalFire.Patch.0|EarthMap.Core.NaturalFire|Patch|2|f64:4097700000000000|1
row488.NaturalFire.Patch.1|EarthMap.Core.NaturalFire|Patch|2|f64:3FE199999999999A|1
row488.NaturalFire.Patch.2|EarthMap.Core.NaturalFire|Patch|2|i32:7411|1
row488.NaturalFire.Patch.3|EarthMap.Core.NaturalFire|Patch|2|f64:3FD3333333333333|1
row488.NaturalFire.Patch.4|EarthMap.Core.NaturalFire|Patch|2|f64:4002666666666666|2
row488.NaturalFire.Patch.5|EarthMap.Core.NaturalFire|Patch|2|i32:7433|1
row488.NaturalFire.Patch.6|EarthMap.Core.NaturalFire|Patch|2|f64:3FC3333333333333|1
row488.NaturalFire.Patch.7|EarthMap.Core.NaturalFire|Patch|2|f64:4014666666666666|2
row488.NaturalFire.Patch.8|EarthMap.Core.NaturalFire|Patch|2|i32:7457|1
row488.NaturalFire.Patch.9|EarthMap.Core.NaturalFire|Patch|2|f64:3FE0000000000000|2
row488.NaturalFire.Patch.10|EarthMap.Core.NaturalFire|Patch|2|f64:400199999999999A|1
row488.NaturalFire.Patch.11|EarthMap.Core.NaturalFire|Patch|2|f64:0000000000000000|1
row488.NaturalFire.Patch.12|EarthMap.Core.NaturalFire|Patch|2|f64:3FF0000000000000|1
row491.ClimateSampler.HotDesert.0|EarthMap.Core.ClimateSampler|HotDesert|3|f64:4051800000000000|1
row491.ClimateSampler.HotDesert.1|EarthMap.Core.ClimateSampler|HotDesert|3|f64:402E000000000000|1
row491.ClimateSampler.HotDesert.2|EarthMap.Core.ClimateSampler|HotDesert|3|f64:3FD0000000000000|1
row491.ClimateSampler.HotDesert.3|EarthMap.Core.ClimateSampler|HotDesert|3|i32:0|1
row491.MountainEcology.PlantingSuitability.0|EarthMap.Core.MountainEcology|PlantingSuitability|8|f64:3F947AE147AE147B|1
row491.MountainEcology.PlantingSuitability.1|EarthMap.Core.MountainEcology|PlantingSuitability|8|f64:3FC3333333333333|1
row491.MountainEcology.PlantingSuitability.2|EarthMap.Core.MountainEcology|PlantingSuitability|8|f64:3FA999999999999A|1
row497.MountainEcology.IceSheetGround.0|EarthMap.Core.MountainEcology|IceSheetGround|4|f64:0000000000000000|1
row497.MountainEcology.IceSheetGround.1|EarthMap.Core.MountainEcology|IceSheetGround|4|i32:0|1
row497.MountainEcology.IceSheetGround.2|EarthMap.Core.MountainEcology|IceSheetGround|4|i32:-1|2
row497.MountainEcology.IceSheetGround.3|EarthMap.Core.MountainEcology|IceSheetGround|4|str:676C6163696174696F6E|1
row497.MountainEcology.IceSheetGround.4|EarthMap.Core.MountainEcology|IceSheetGround|4|f64:3FA999999999999A|2
row497.MountainEcology.IceSheetGround.5|EarthMap.Core.MountainEcology|IceSheetGround|4|str:6C676D|1
row497.MountainEcology.IceSheetGround.6|EarthMap.Core.MountainEcology|IceSheetGround|4|i32:1|5
row497.MountainEcology.IceSheetGround.7|EarthMap.Core.MountainEcology|IceSheetGround|4|f64:4022000000000000|1
row510.RegionalTreePicker.Collect.AcaciaMinimum|EarthMap.Core.RegionalTreePicker|Collect|4|i32:8|1
row510.RegionalTreePicker.Collect.AcaciaMaximum|EarthMap.Core.RegionalTreePicker|Collect|4|i32:40|1
row510.RegionalTreePicker.EvalLegacy.AcaciaMinimum|EarthMap.Core.RegionalTreePicker|EvalLegacy|6|i32:8|2
row510.RegionalTreePicker.EvalLegacy.AcaciaMaximum|EarthMap.Core.RegionalTreePicker|EvalLegacy|6|i32:40|1
row581.FelinaeRepair.Provider|EarthMap.EarthFaunaSystem+<>c|<RepairFelinae>b__37_0|1|str:66656C696E6165|1
row510.RegionalTreePicker.Map.0|EarthMap.Core.RegionalTreePicker|Map|7|f32:3F000000|1
row510.RegionalTreePicker.Map.1|EarthMap.Core.RegionalTreePicker|Map|7|f32:40000000|3
row510.RegionalTreePicker.Collect.0|EarthMap.Core.RegionalTreePicker|Collect|4|f32:3F800000|2
row510.RegionalTreePicker.Factor.0|EarthMap.Core.RegionalTreePicker|Factor|2|f32:3F800000|1
row510.RegionalTreePicker.EvalGroup.0|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:3F800000|3
row510.RegionalTreePicker.EvalGroup.1|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:40000000|2
row510.RegionalTreePicker.EvalGroup.2|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:40200000|1
row510.RegionalTreePicker.EvalGroup.3|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:3F8CCCCD|3
row510.RegionalTreePicker.EvalGroup.4|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:3FC00000|1
row510.RegionalTreePicker.EvalGroup.5|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:3F99999A|2
row510.RegionalTreePicker.EvalGroup.6|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:3E99999A|3
row510.RegionalTreePicker.EvalGroup.7|EarthMap.Core.RegionalTreePicker|EvalGroup|8|f32:3F000000|1
row510.RegionalTreePicker.EvalVanilla.0|EarthMap.Core.RegionalTreePicker|EvalVanilla|6|f32:40000000|2
row510.RegionalTreePicker.EvalVanilla.1|EarthMap.Core.RegionalTreePicker|EvalVanilla|6|f64:3FF3333333333333|5
row510.RegionalTreePicker.EvalVanilla.2|EarthMap.Core.RegionalTreePicker|EvalVanilla|6|f32:3F800000|2
row510.RegionalTreePicker.EvalVanilla.3|EarthMap.Core.RegionalTreePicker|EvalVanilla|6|f32:40A00000|1
row510.RegionalTreePicker.EvalEarth.0|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:40000000|4
row510.RegionalTreePicker.EvalEarth.1|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:3F000000|1
row510.RegionalTreePicker.EvalEarth.2|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:43FA0000|1
row510.RegionalTreePicker.EvalEarth.3|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:3F800000|3
row510.RegionalTreePicker.EvalEarth.4|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f64:3FF3333333333333|3
row510.RegionalTreePicker.EvalEarth.5|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:3FC00000|1
row510.RegionalTreePicker.EvalEarth.6|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:40900000|1
row510.RegionalTreePicker.EvalEarth.7|EarthMap.Core.RegionalTreePicker|EvalEarth|9|f32:3DCCCCCD|1
row510.RegionalTreePicker.Diversity.0|EarthMap.Core.RegionalTreePicker|Diversity|3|f32:3F800000|1
row510.RegionalTreePicker.BlendShare.0|EarthMap.Core.RegionalTreePicker|BlendShare|1|f32:3F000000|1
row510.RegionalTreePicker.BlendShare.1|EarthMap.Core.RegionalTreePicker|BlendShare|1|f32:40200000|1
row510.RegionalTreePicker.BlendShare.2|EarthMap.Core.RegionalTreePicker|BlendShare|1|f32:3FC00000|1
row510.RegionalTreePicker.BlendShare.3|EarthMap.Core.RegionalTreePicker|BlendShare|1|f32:3F800000|1
row510.RegionalTreePicker.Reject.0|EarthMap.Core.RegionalTreePicker|Reject|4|f32:3F800000|1
row510.RegionalTreePicker.Pick.0|EarthMap.Core.RegionalTreePicker|Pick|4|f32:3F800000|1
row510.RegionalTreePicker.Expected.0|EarthMap.Core.RegionalTreePicker|Expected|3|f32:3F800000|1
row521.OpenLandField.RawPatch.0|EarthMap.Core.OpenLandField|RawPatch|3|f64:3FE6666666666666|1
row521.OpenLandField.RawPatch.1|EarthMap.Core.OpenLandField|RawPatch|3|f64:3FD3333333333333|1
row521.OpenLandField.RawPatch.2|EarthMap.Core.OpenLandField|RawPatch|3|f64:400599999999999A|2
row521.OpenLandField.RawPatch.3|EarthMap.Core.OpenLandField|RawPatch|3|f64:3FD7AE147AE147AE|1
row521.OpenLandField.RawPatch.4|EarthMap.Core.OpenLandField|RawPatch|3|f64:3FE6B851EB851EB8|1
row521.OpenLandField.RawPatch.5|EarthMap.Core.OpenLandField|RawPatch|3|i32:1|1
row521.OpenLandField.PatchQuantiles.0|EarthMap.Core.OpenLandField|PatchQuantiles|0|f64:3FE6666666666666|1
row521.OpenLandField.PatchQuantiles.1|EarthMap.Core.OpenLandField|PatchQuantiles|0|i32:1|6
row521.OpenLandField.PatchQuantiles.2|EarthMap.Core.OpenLandField|PatchQuantiles|0|i32:5|1
row521.OpenLandField.PatchQuantiles.3|EarthMap.Core.OpenLandField|PatchQuantiles|0|f64:3FD3333333333333|1
row521.OpenLandField.PatchQuantiles.4|EarthMap.Core.OpenLandField|PatchQuantiles|0|i32:6|1
row521.OpenLandField.ComputeTerrain.0|EarthMap.Core.OpenLandField|ComputeTerrain|2|i32:1|96
row521.OpenLandField.ComputeTerrain.1|EarthMap.Core.OpenLandField|ComputeTerrain|2|i32:6|1
row521.OpenLandField.ComputeTerrain.2|EarthMap.Core.OpenLandField|ComputeTerrain|2|i32:5|1
row521.OpenLandField.ComputeTerrain.3|EarthMap.Core.OpenLandField|ComputeTerrain|2|i32:8301|1
row521.OpenLandField.ClassAt.0|EarthMap.Core.OpenLandField|ClassAt|7|i32:8201|1
row521.OpenLandField.ClassAt.1|EarthMap.Core.OpenLandField|ClassAt|7|i32:1|6
row521.OpenLandField.ClassAt.2|EarthMap.Core.OpenLandField|ClassAt|7|i32:8501|1
row521.OpenLandField.ClassAt.3|EarthMap.Core.OpenLandField|ClassAt|7|i32:8801|1
row521.OpenLandField.ClassAt.4|EarthMap.Core.OpenLandField|ClassAt|7|f64:3FD3333333333333|1
row521.OpenLandField.ClassAt.5|EarthMap.Core.OpenLandField|ClassAt|7|i32:8901|1
row521.OpenLandField.ClassAt.6|EarthMap.Core.OpenLandField|ClassAt|7|i32:8601|1
row521.OpenLandField.ClassAt.7|EarthMap.Core.OpenLandField|ClassAt|7|i32:8401|1
row521.OpenLandField.ClassAt.8|EarthMap.Core.OpenLandField|ClassAt|7|i32:6|1
row523.OpenLandField..ctor.0|EarthMap.Core.OpenLandField|.ctor|18|i32:9157|1
row523.EarthModelBuilder.Ecology.0|EarthMap.EarthModelBuilder|Ecology|3|i32:2318|1
row525.OpenLandField.ComputeTerrain.0|EarthMap.Core.OpenLandField|ComputeTerrain|2|f64:3F7A9FBE76C8B439|0
row525.OpenLandField.FireSite.0|EarthMap.Core.OpenLandField|FireSite|4|f64:3F7A9FBE76C8B439|0
row525.OpenLandField.Describe.0|EarthMap.Core.OpenLandField|Describe|2|f64:3F7A9FBE76C8B439|0
row526.OpenLandField.ClassAt.0|EarthMap.Core.OpenLandField|ClassAt|7|f64:4028000000000000|1
row526.OpenLandField.ClassAt.1|EarthMap.Core.OpenLandField|ClassAt|7|f64:3FD3333333333333|1
row526.OpenLandField.ClassAt.2|EarthMap.Core.OpenLandField|ClassAt|7|f64:3FEFF7CED916872B|1
row526.OpenLandField.ClassAt.3|EarthMap.Core.OpenLandField|ClassAt|7|i32:3|1
row526.OpenLandField.FuelAt.0|EarthMap.Core.OpenLandField|FuelAt|6|f64:3FE0000000000000|1
row526.OpenLandField.FuelAt.1|EarthMap.Core.OpenLandField|FuelAt|6|f64:3FEB333333333333|1
row526.OpenLandField.FireSite.0|EarthMap.Core.OpenLandField|FireSite|4|f64:3FE0000000000000|1
row526.OpenLandField.FireFuel.0|EarthMap.Core.OpenLandField|FireFuel|2|f64:3FE0000000000000|2
row526.OpenLandField.FireFuel.1|EarthMap.Core.OpenLandField|FireFuel|2|f64:3FD3333333333333|1
row526.OpenLandField.FireFuel.2|EarthMap.Core.OpenLandField|FireFuel|2|f64:3FE6666666666666|1
row526.OpenLandField.SummerWind.0|EarthMap.Core.OpenLandField|SummerWind|2|i32:11|1
row526.OpenLandField.SummerWind.1|EarthMap.Core.OpenLandField|SummerWind|2|i32:12|1
row526.OpenLandField.SummerWind.2|EarthMap.Core.OpenLandField|SummerWind|2|i32:5|1
row526.OpenLandField.SummerWind.3|EarthMap.Core.OpenLandField|SummerWind|2|f64:3FE0000000000000|1
row526.OpenLandField.SummerWind.4|EarthMap.Core.OpenLandField|SummerWind|2|f64:4028000000000000|1
row526.OpenLandField.SummerWind.5|EarthMap.Core.OpenLandField|SummerWind|2|i32:3|1
row526.OpenLandField.SummerWind.6|EarthMap.Core.OpenLandField|SummerWind|2|f64:4008000000000000|2
row526.OpenLandField.Describe.0|EarthMap.Core.OpenLandField|Describe|2|i32:5|2
row526.OpenLandField.Describe.1|EarthMap.Core.OpenLandField|Describe|2|i32:3|3
row526.OpenLandField.Describe.3|EarthMap.Core.OpenLandField|Describe|2|i32:11|1
row526.OpenLandField.Describe.4|EarthMap.Core.OpenLandField|Describe|2|i32:12|1
row527.OpenLandField.ComputeTerrain.0|EarthMap.Core.OpenLandField|ComputeTerrain|2|f64:3FE0000000000000|3
row527.LandSamples..ctor.0|EarthMap.Core.LandSamples|.ctor|4|f64:3FE0000000000000|2
row527.OpenLandField.CdfOf.0|EarthMap.Core.OpenLandField|CdfOf|3|f64:3FE0000000000000|1
row527.OpenLandField.Rank.0|EarthMap.Core.OpenLandField|Rank|5|f64:3FE0000000000000|5
row527.OpenLandField.ComputeRawClasses.0|EarthMap.Core.OpenLandField|ComputeRawClasses|2|f64:3FE0000000000000|2
row527.OpenLandField.TreeKeep.0|EarthMap.Core.OpenLandField|TreeKeep|2|f64:3FE0000000000000|2
row527.OpenLandField.FuelAt.0|EarthMap.Core.OpenLandField|FuelAt|6|f64:3FE0000000000000|1
row527.OpenLandField.FireSite.0|EarthMap.Core.OpenLandField|FireSite|4|f64:3FE0000000000000|1
row527.OpenLandField.FireFuel.0|EarthMap.Core.OpenLandField|FireFuel|2|f64:3FE0000000000000|2
row527.OpenLandField.SummerWind.0|EarthMap.Core.OpenLandField|SummerWind|2|f64:3FE0000000000000|1
row527.OpenLandField.RiverCrossings.0|EarthMap.Core.OpenLandField|RiverCrossings|2|f64:3FE0000000000000|2
row527.OpenLandField.FireInputsOfCell.0|EarthMap.Core.OpenLandField|FireInputsOfCell|2|f64:3FE0000000000000|2
row527.OpenLandField.<TreeKeep>g__F|79_0.0|EarthMap.Core.OpenLandField|<TreeKeep>g__F|79_0|3|f64:3FE0000000000000|2
row527.OpenLandField.<RiverCrossings>g__Step|87_0.0|EarthMap.Core.OpenLandField|<RiverCrossings>g__Step|87_0|4|f64:3FE0000000000000|1
row548.EarthTrees.Pick.0|EarthMap.EarthTrees|Pick|9|i32:16|7
row548.EarthTrees.Pick.1|EarthMap.EarthTrees|Pick|9|i32:32|3
row548.TreeSites.Chunk.At.0|EarthMap.Core.TreeSites+Chunk|At|3|i32:16|2
row548.TreeSites.Chunk.At.1|EarthMap.Core.TreeSites+Chunk|At|3|i32:32|2
row548.EarthTrees.Pick.2|EarthMap.EarthTrees|Pick|9|f64:3FC999999999999A|1
row548.EarthTrees.Pick.3|EarthMap.EarthTrees|Pick|9|f64:3F947AE147AE147B|3
row552.SiteSoil.Classify.0|EarthMap.Core.SiteSoil|Classify|1|f64:4039000000000000|1
row552.SiteSoil.Classify.1|EarthMap.Core.SiteSoil|Classify|1|f64:403E000000000000|2
row552.SiteSoil.Classify.2|EarthMap.Core.SiteSoil|Classify|1|f64:4031000000000000|1
row552.SiteSoil.Classify.3|EarthMap.Core.SiteSoil|Classify|1|f64:4019333333333333|1
row552.SiteSoil.Classify.4|EarthMap.Core.SiteSoil|Classify|1|f64:403B000000000000|1
row552.SiteSoil.Classify.5|EarthMap.Core.SiteSoil|Classify|1|f64:4014000000000000|1
row552.SiteSoil.Classify.6|EarthMap.Core.SiteSoil|Classify|1|f64:4018000000000000|1
row552.SiteSoil.Classify.7|EarthMap.Core.SiteSoil|Classify|1|f64:3FE0000000000000|1
row556.SurfaceChunk..ctor.0|EarthMap.AlpineSurfacePass+SurfaceChunk|.ctor|2|i32:16|2
row563.AlpineSurfacePass.Column.0|EarthMap.AlpineSurfacePass|Column|3|i32:2|8
row563.AlpineSurfacePass.Column.1|EarthMap.AlpineSurfacePass|Column|3|f64:3FE0000000000000|4
row563.AlpineSurfacePass.Column.2|EarthMap.AlpineSurfacePass|Column|3|f64:4000000000000000|4
row563.AlpineSurfacePass.ClearPlantAbove.0|EarthMap.AlpineSurfacePass|ClearPlantAbove|4|i32:2|1
row563.AlpineSurfacePass.Glacier.0|EarthMap.AlpineSurfacePass|Glacier|6|f64:4000000000000000|1
row563.AlpineSurfacePass.Glacier.1|EarthMap.AlpineSurfacePass|Glacier|6|i32:2|2
row563.AlpineSurfacePass.Glacier.2|EarthMap.AlpineSurfacePass|Glacier|6|f64:4008000000000000|1
row563.AlpineSurfacePass.Glacier.3|EarthMap.AlpineSurfacePass|Glacier|6|f64:3FE0000000000000|2
row563.AlpineSurfacePass.AlpineColumn.0|EarthMap.AlpineSurfacePass|AlpineColumn|14|i32:2|6
row563.AlpineSurfacePass.AlpineColumn.1|EarthMap.AlpineSurfacePass|AlpineColumn|14|f64:4008000000000000|2
row563.AlpineSurfacePass.AlpineColumn.2|EarthMap.AlpineSurfacePass|AlpineColumn|14|f64:3FE0000000000000|2
row563.AlpineSurfacePass.<Column>g__Gradient|11_0.0|EarthMap.AlpineSurfacePass|<Column>g__Gradient|11_0|1|f64:4000000000000000|1
row570.AlpineSurfacePass.AlpineColumn.0|EarthMap.AlpineSurfacePass|AlpineColumn|14|i32:31|1
row581.EarthFaunaSystem.RepairFelinae.0|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:302E322E3134|1
row581.EarthFaunaSystem.RepairFelinae.1|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:66656C696E61653A656E7469746965732F6C616E642F66656C696E61652E6A736F6E|1
row581.EarthFaunaSystem.RepairFelinae.2|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:69646C65536F756E6452616E6765427954797065|2
row581.EarthFaunaSystem.RepairFelinae.3|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:736F756E6473427954797065|1
row581.EarthFaunaSystem.RepairFelinae.4|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:2A2D6164756C742D2A|1
row581.EarthFaunaSystem.RepairFelinae.5|EarthMap.EarthFaunaSystem|RepairFelinae|1|i32:36|2
row581.EarthFaunaSystem.RepairFelinae.6|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:2A2D626162792D2A|1
row581.EarthFaunaSystem.RepairFelinae.7|EarthMap.EarthFaunaSystem|RepairFelinae|1|i32:12|2
row581.EarthFaunaSystem.RepairFelinae.8|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:2A2D6164756C742D2A2D6361726163616C6361726163616C|1
row581.EarthFaunaSystem.RepairFelinae.9|EarthMap.EarthFaunaSystem|RepairFelinae|1|str:2A2D626162792D2A2D6361726163616C6361726163616C|1
row590.PlantSites.CellCentre.0|EarthMap.Core.PlantSites|CellCentre|1|i32:3|1
row590.PlantSites.CellCentre.1|EarthMap.Core.PlantSites|CellCentre|1|f64:4010000000000000|1
row592.PlantSites.Arable.0|EarthMap.Core.PlantSites|Arable|4|f64:3FE0000000000000|2
row514.ClimateSampler.Lapse.0|EarthMap.Core.ClimateSampler|Lapse|1|f64:3F7A9FBE76C8B439|1
row514.ClimateSampler.Lapse.1|EarthMap.Core.ClimateSampler|Lapse|3|f64:3F7A9FBE76C8B439|1
row514.TerrainModel.ClimateSampleAt.0|EarthMap.Core.TerrainModel|ClimateSampleAt|5|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.RiparianWeight.0|EarthMap.Core.TerrainModel|RiparianWeight|3|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.WarmMonthAtGround.0|EarthMap.Core.TerrainModel|WarmMonthAtGround|2|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.ZoneDriversAt.0|EarthMap.Core.TerrainModel|ZoneDriversAt|2|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.Potential.0|EarthMap.Core.TerrainModel|Potential|4|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.ShrubPotential.0|EarthMap.Core.TerrainModel|ShrubPotential|2|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.TrueTemperature.0|EarthMap.Core.TerrainModel|TrueTemperature|3|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.FrozenAllYear.0|EarthMap.Core.TerrainModel|FrozenAllYear|3|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.Lapse.0|EarthMap.Core.TerrainModel|Lapse|2|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.ApplyRiver.0|EarthMap.Core.TerrainModel|ApplyRiver|3|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.DriesOut.0|EarthMap.Core.TerrainModel|DriesOut|2|f64:3F7A9FBE76C8B439|0
row514.TerrainModel.OutlineRiver.0|EarthMap.Core.TerrainModel|OutlineRiver|5|f64:3F7A9FBE76C8B439|0
row515.MarineEcology.CoralHabitat.0|EarthMap.Core.MarineEcology|CoralHabitat|2|f64:4034000000000000|1
row515.MarineEcology.CoralHabitat.1|EarthMap.Core.MarineEcology|CoralHabitat|2|f64:4032000000000000|1
row73.RegionalFaunaCatalog.InMask.0|EarthMap.Core.RegionalFaunaCatalog|InMask|3|f64:3F7B6B90F1FE94F0|2
row73.RegionalFaunaCatalog.InMask.1|EarthMap.Core.RegionalFaunaCatalog|InMask|3|f64:415854A640000000|2
row73.RegionalFaunaCatalog.InMask.2|EarthMap.Core.RegionalFaunaCatalog|InMask|3|f64:4170901E90000000|1
row73.RegionalFaunaCatalog.InMask.3|EarthMap.Core.RegionalFaunaCatalog|InMask|3|f64:40F78E645B05B05B|1
row73.RegionalFaunaCatalog.InMask.4|EarthMap.Core.RegionalFaunaCatalog|InMask|3|f64:415C082780000000|1
row73.RegionalFaunaCatalog.InMask.5|EarthMap.Core.RegionalFaunaCatalog|InMask|3|f64:40F7902F52EDF8CA|1
row73.RegionalFaunaCatalog.InMask.6|EarthMap.Core.RegionalFaunaCatalog|InMask|3|i32:360|2
row73.RegionalFaunaCatalog.InMask.7|EarthMap.Core.RegionalFaunaCatalog|InMask|3|i32:142|1
row73.RegionalFaunaCatalog.MaskCellCenter.0|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|f64:3F7B6B90F1FE94F0|2
row73.RegionalFaunaCatalog.MaskCellCenter.1|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|f64:C170901E90000000|1
row73.RegionalFaunaCatalog.MaskCellCenter.2|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|f64:40F78E645B05B05B|1
row73.RegionalFaunaCatalog.MaskCellCenter.3|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|f64:415C082780000000|1
row73.RegionalFaunaCatalog.MaskCellCenter.4|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|f64:40F7902F52EDF8CA|1
row73.RegionalFaunaCatalog.MaskCellCenter.5|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|f64:415854A640000000|2
row73.RegionalFaunaCatalog.MaskCellCenter.6|EarthMap.Core.RegionalFaunaCatalog|MaskCellCenter|2|i32:20|1
""";
}
