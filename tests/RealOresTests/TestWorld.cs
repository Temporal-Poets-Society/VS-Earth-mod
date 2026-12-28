using EarthMap.Core;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>The files the rules read, and the same numbers read a second time, so that the tests know what to expect on their own.</summary>
static class Files
{
    public static string Root, Config;
    public static readonly RealOreFiles Data = RealOreFiles.Shipped;
    public static string LevelsFile => Path.Combine(Root, "earthdata", Data.Levels.Name);
    public static Dictionary<string, JsonObject> KindFiles;
    public static RealOreKind[] Kinds;
    public static string Settings, PlacesText;
    public static Dictionary<string, VanillaSpot> Vanilla;
    public static RealOreLevels Levels;
    public static RealOreDirections Directions;

    public static void Load(string root)
    {
        Root = root; Config = Path.Combine(root, "assets", "earth", "config");
        KindFiles = Directory.GetFiles(Path.Combine(Config, "ore-types"), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f), f => JsonNode.Parse(File.ReadAllText(f)).AsObject());
        Kinds = KindFiles.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => RealOreKind.Read(k.Key, k.Value.ToJsonString())).ToArray();
        Settings = Text("ore-settings.json"); PlacesText = Text(Data.Places);
        Vanilla = VanillaSpot.Read(Text("ore-vanilla-spots.json"));
        Levels = new RealOreLevels(File.ReadAllBytes(LevelsFile));
        Directions = new RealOreDirections(File.ReadAllBytes(Path.Combine(Config, Data.Directions)));
    }

    public static string Text(string name) => File.ReadAllText(Path.Combine(Config, name));
    public static RealOreKind Kind(string name) => Kinds.First(k => k.Name == name);

    public static double Number(this JsonNode at, params string[] path)
    {
        foreach (string key in path) at = at[key];
        return at.GetValue<double>();
    }
    /// <summary>The settings file with a few numbers changed, each written as chances.ground.likely.</summary>
    public static string SettingsWith(params (string Path, double Value)[] changes)
    {
        var root = JsonNode.Parse(Settings).AsObject();
        foreach (var (path, value) in changes)
        {
            var parts = path.Split('.'); JsonNode at = root;
            foreach (string part in parts[..^1]) at = at[part];
            if (at.AsObject().ContainsKey(parts[^1])) at[parts[^1]] = value; else throw new ArgumentException(path);
        }
        return root.ToJsonString();
    }
}

/// <summary>Ground made up for a test.</summary>
sealed class Ground : IRockBelow
{
    public Func<double, double, bool> Land = (_, _) => true;
    public Func<int, double, double, int, bool> Right = (_, _, _, _) => true;
    public bool IsLand(double x, double z) => Land(x, z);
    public bool IsRight(int kind, double x, double z, int depth) => Right(kind, x, z, depth);
    public static readonly Ground AllRight = new();
}

/// <summary>Worlds and maps made up for a test, in the form the game's files have.</summary>
static class TestWorld
{
    public const double At100 = 1113.2, At10 = 11132;

    /// <summary>A plain world: x from 0 at 180 degrees west, z from 0 at the north pole.</summary>
    public static EarthGeometry Geometry(double blocksPerDegree) => new()
    { RingStart = 0, RingLength = 360 * blocksPerDegree, Wraps = true, Gutter = 0, EquatorZ = 90 * blocksPerDegree, BlocksPerDegreeZ = blocksPerDegree, SeamLon0 = -180 };

    /// <summary>A map of levels in cells of one degree; the sea is where the level is below 0.</summary>
    public static RealOreLevels Levels(Func<string, double, double, int> level, Func<double, double, bool> ice = null)
    {
        const int rows = 180, cols = 360;
        var names = Files.Kinds.Select(k => k.Map).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
        int At(string map, int r, int c) => r < 0 || c < 0 ? 0 : Math.Max(0, level(map, 89.5 - r, c - 179.5));
        var land = new byte[rows * cols / 8]; int count = 0;
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) if (level(names[0], 89.5 - r, c - 179.5) >= 0) { land[(r * cols + c) >> 3] |= (byte)(1 << ((r * cols + c) & 7)); count++; }
        using var body = new MemoryStream(); body.Write(land);
        if (ice != null)
        {
            var bits = new byte[land.Length];
            for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) if (ice(89.5 - r, c - 179.5)) bits[(r * cols + c) >> 3] |= (byte)(1 << ((r * cols + c) & 7));
            body.Write(bits);
        }
        foreach (string map in names)
        {
            var packed = new byte[(count + 3) / 4]; int n = 0;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (level(names[0], 89.5 - r, c - 179.5) < 0) continue;
                    int left = At(map, r, c - 1), up = At(map, r - 1, c), corner = At(map, r - 1, c - 1);
                    int differs = At(map, r, c) - (left == corner ? up : left) & 3;
                    packed[n >> 2] |= (byte)(differs << (n & 3) * 2); n++;
                }
            body.Write(packed);
        }
        var head = ice == null ? JsonSerializer.SerializeToUtf8Bytes(new { rows, cols, land = count, maps = names }) : JsonSerializer.SerializeToUtf8Bytes(new { rows, cols, land = count, iceLands = new[] { "ATA" }, maps = names });
        var length = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(length, head.Length);
        return new RealOreLevels(Encoding.ASCII.GetBytes("EOL1").Concat(length).Concat(head).Concat(Packed(body.ToArray())).ToArray());
    }
    public static RealOreLevels Everywhere(RealOreLevel level) => Levels((_, _, _) => (int)level);

    /// <summary>A map of directions in cells of one degree: compass degrees, or null where the land has none.</summary>
    public static RealOreDirections Directions(Func<double, double, double?> degrees)
    {
        const int rows = 180, cols = 360;
        var grid = new byte[rows * cols];
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) grid[r * cols + c] = degrees(89.5 - r, c - 179.5) is double d ? (byte)(Math.Round(d / .75) % 240) : (byte)255;
        var head = new byte[8]; Encoding.ASCII.GetBytes("EOD1").CopyTo(head, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(4), rows); BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(6), cols);
        return new RealOreDirections(head.Concat(Packed(grid)).ToArray());
    }
    public static readonly RealOreDirections NoDirection = Directions((_, _) => null);

    static byte[] Packed(byte[] body)
    {
        using var to = new MemoryStream();
        using (var pack = new BrotliStream(to, CompressionLevel.Fastest, true)) pack.Write(body);
        return to.ToArray();
    }

    public sealed record Place(string Group, string Name, double Lat, double Lon, double Km, int Size, double? Direction = null);

    /// <summary>A list of known places; the group is a map, or a kind of coal.</summary>
    public static RealOrePlaces Places(params Place[] places)
    {
        var coals = Files.Kinds.Where(k => k.Coal != null).Select(k => k.Coal).ToHashSet();
        JsonObject List(IEnumerable<Place> some)
        {
            var list = new JsonObject();
            foreach (var group in some.GroupBy(p => p.Group))
                list[group.Key] = new JsonArray(group.Select(p => { var row = new JsonArray(p.Name, p.Lat, p.Lon, p.Km, p.Size); if (p.Direction is double d) row.Add(d); return (JsonNode)row; }).ToArray());
            return list;
        }
        return new RealOrePlaces(new JsonObject { ["places"] = List(places.Where(p => !coals.Contains(p.Group))), ["coal"] = List(places.Where(p => coals.Contains(p.Group))) }.ToJsonString());
    }
    /// <summary>The group a kind's places are listed under.</summary>
    public static string GroupOf(RealOreKind kind) => kind.Coal ?? kind.Map;

    public static RealOrePlan Plan(IEnumerable<RealOreKind> kinds, string settings, RealOreLevels levels, RealOrePlaces places, EarthGeometry geometry, long seed = 1318, RealOreDirections directions = null)
        => new(kinds, RealOreSettings.Read(settings), Files.Vanilla, levels, directions ?? NoDirection, places, geometry, seed);

    const int Deepest = 400;
    /// <summary>The ore blocks of each kind a chunk gets, laid as the page says: right rock turns into ore, and what one body has taken stays.</summary>
    public static long[] OreIn(RealOrePlan plan, int chunkX, int chunkZ, IRockBelow rock, IEnumerable<RealOreBody> bodies = null)
    {
        var ore = new long[plan.Kinds.Length];
        var taken = new System.Collections.BitArray(1024 * Deepest);
        foreach (var body in bodies ?? plan.Reaching(chunkX, chunkZ, rock))
            for (int i = 0; i < 1024; i++)
                for (int x = chunkX * 32 + i % 32, z = chunkZ * 32 + i / 32, depth = Math.Max(0, body.Top); depth <= Math.Min(body.Bottom, Deepest - 1); depth++)
                {
                    if (taken[i * Deepest + depth]) continue;
                    var part = body.At(x, z, depth);
                    if (part == RealOreBody.Part.Rock || part == RealOreBody.Part.Rest && plan.Kinds[body.Kind].Rest == null || !rock.IsRight(body.Kind, x + .5, z + .5, depth)) continue;
                    taken[i * Deepest + depth] = true;
                    if (part == RealOreBody.Part.Ore) ore[body.Kind]++;
                }
        return ore;
    }

    /// <summary>The same for a whole area of chunks, both ends included.</summary>
    public static long[] OreIn(RealOrePlan plan, int x0, int z0, int x1, int z1, IRockBelow rock)
    {
        var all = new long[plan.Kinds.Length]; int wide = x1 - x0 + 1;
        Parallel.For(0, wide * (z1 - z0 + 1), () => new long[all.Length], (n, _, mine) => { var here = OreIn(plan, x0 + n % wide, z0 + n / wide, rock); for (int k = 0; k < mine.Length; k++) mine[k] += here[k]; return mine; },
            mine => { lock (all) for (int k = 0; k < all.Length; k++) all[k] += mine[k]; });
        return all;
    }

    public static int ChunkOf(double at) => (int)Math.Floor(at / 32);
    /// <summary>All fields of the known places of a world.</summary>
    public static List<KnownFields.Field> AllFields(RealOrePlan plan, EarthGeometry g, IRockBelow rock) => plan.Fields.Near(g.RingStart, g.EquatorZ - 90 * g.BlocksPerDegreeZ, g.RingStart + g.RingLength, g.EquatorZ + 90 * g.BlocksPerDegreeZ, rock, false).ToList();
    /// <summary>The ore blocks one field gives, without its neighbours.</summary>
    public static long OreOf(RealOrePlan plan, KnownFields.Field f, IRockBelow rock)
        => OreIn(plan, ChunkOf(f.X - f.Edge), ChunkOf(f.Z - f.Edge), ChunkOf(f.X + f.Edge), ChunkOf(f.Z + f.Edge), rock)[f.Kind];

    public static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, a = Math.Pow(Math.Sin((lat2 - lat1) * r / 2), 2) + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Pow(Math.Sin((lon2 - lon1) * r / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}