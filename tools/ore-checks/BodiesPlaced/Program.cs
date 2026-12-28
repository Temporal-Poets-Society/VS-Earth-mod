// Ore check "every body is placed": the rules, the pass mark and how to run it are in tools/ore-checks/README.md.
using System.Globalization;
using EarthMap.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;

const double WithinShare = .20, MustBeWithin = .95;   // plan 3.3: "95 % within 20 %"
const double EmptyByChanceBelow = 7;                 // blocks asked; at 7 a body is empty by chance once in a thousand
const double DeeperThanBase = 1.25;                  // a body may end this many times deeper than its stated base, and one block
const int Seed = 1318, SeaLevel = 110;
const long MostColumns = 3_000_000;                   // a larger body is laid in evenly spread rows of columns

int rules = OreBackground.CurrentRules;
string root = null, list = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--rules") rules = int.Parse(args[++i]);
    else if (args[i] == "--list") list = args[++i];
    else root = args[i];
}
if (root == null) { Console.Error.WriteLine("usage: BodiesPlaced <repo root> [--rules 5|6] [--list <file>]"); return 2; }

// metres per block across, and down at the surface, as the play styles have them
var scales = new (string Name, double Across, double Down)[] { ("1:100", 100, 25), ("1:25", 25, 22), ("1:10", 10, 9.7) };

var catalogue = new OreDepositCatalog();
foreach (string file in Directory.GetFiles(Path.Combine(root, "assets", "earth", "config", "ore-deposits-v1"), "*.json").Order(StringComparer.Ordinal))
    catalogue.AddFile(Path.GetFileName(file), File.ReadAllText(file));
foreach (var ore in catalogue.Deposits.SelectMany(d => d.Ores)) ore.Slot = 0;   // every ore counts as installed

bool pass = true;
var lines = new List<string> { "scale\tresult\tdeposit\tshape\tasked\tplaced\tbase\tdeepest" };
foreach (var (name, across, down) in scales)
{
    var curve = DepthCurve.For(DepthCurve.Default, down, SeaLevel);
    double blocksPerDegree = OreScale.MetresPerDegree / across;
    var scale = new OreScale(0, 360 * blocksPerDegree, 0, 90 * blocksPerDegree, blocksPerDegree, -169.25, curve);
    var plan = new OreDepositPlan(catalogue, scale, Seed, 1, null, rules);
    var results = new (Result Result, double Asked, double Placed, int Base, int Deepest)[plan.Bodies.Length];
    Parallel.For(0, plan.Bodies.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
    {
        var body = plan.Bodies[i];
        double asked = ExpectedBlocks.Of(body.D, across, curve), placed = Lay(plan, body, out int every, out int deepest);
        results[i] = (Judge(asked, placed, every), asked, placed, (int)Math.Ceiling(curve.Blocks(body.D.BaseM)), deepest);
    });
    for (int i = 0; i < results.Length; i++)
        lines.Add($"{name}\t{results[i].Result}\t{plan.Bodies[i].D.Id}\t{plan.Bodies[i].D.Shape}\t{results[i].Asked:0.##}\t{results[i].Placed:0}\t{results[i].Base}\t{results[i].Deepest}");

    int Count(Result r) => results.Count(x => x.Result == r);
    int judged = results.Length - Count(Result.SmallerThanABlock);
    double right = (Count(Result.Right) + Count(Result.EmptyByChance)) / (double)judged;
    int tooDeep = results.Count(x => x.Deepest > DeeperThanBase * x.Base + 1);
    bool ok = Count(Result.Nothing) == 0 && right >= MustBeWithin && tooDeep == 0;
    pass &= ok;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {judged} bodies of a block or more; {right:0.0%} right, {Count(Result.Nothing)} placed nothing "
        + $"(and {Count(Result.EmptyByChance)} of a few blocks by chance), "
        + $"{Count(Result.Less)} too little, {Count(Result.More)} too much, {tooDeep} reach far below their base; {Count(Result.SmallerThanABlock)} smaller than a block at this scale");
    foreach (var shape in plan.Bodies.Select((b, i) => (b.D.Shape, results[i])).Where(x => x.Item2.Result is Result.Less or Result.More or Result.Nothing).GroupBy(x => x.Shape))
        Console.WriteLine($"       {shape.Key}: {shape.Count()} wrong, placed {shape.Sum(x => x.Item2.Placed) / shape.Sum(x => x.Item2.Asked):0.00} of what they ask in all");
}
if (list != null) File.WriteAllLines(list, lines);
return pass ? 0 : 1;

/// Lays a body in rock that may hold it at every depth, and counts. A huge body is laid in every n-th row and counted n times.
static double Lay(OreDepositPlan plan, OreDepositPlan.Body body, out int every, out int deepest)
{
    plan.TryEnsure(body);
    var rock = new OpenRock();
    long width = body.MaxX - body.MinX + 1L, rows = body.MaxZ - body.MinZ + 1L;
    every = (int)Math.Max(1, width * rows / MostColumns);
    double count = 0;
    for (int z = body.MinZ + every / 2; z <= body.MaxZ; z += every)
        for (int x = body.MinX; x <= body.MaxX; x++)
            count += plan.PlaceBody(body, x, z, rock);
    deepest = rock.Deepest;
    return count * every;
}

/// Each block is a draw, so a count strays from what is asked by about its square root; three times that is still chance.
static Result Judge(double asked, double placed, int every)
{
    if (asked < 1) return Result.SmallerThanABlock;
    if (placed == 0) return asked < EmptyByChanceBelow ? Result.EmptyByChance : Result.Nothing;
    double allowed = Math.Max(WithinShare * asked, 3 * Math.Sqrt(asked * every));
    return Math.Abs(placed - asked) <= allowed ? Result.Right : placed < asked ? Result.Less : Result.More;
}

enum Result { Right, EmptyByChance, Nothing, Less, More, SmallerThanABlock }

/// <summary>Rock that may hold every ore at every depth, and remembers the deepest block laid.</summary>
sealed class OpenRock : IOreColumn
{
    public int Top => 1000;
    public int Floor => 1;
    public int Deepest;
    public bool Allows(OreDepositCatalog.Ore ore, int depth, OreWhere where) => true;
    public bool Place(OreDepositCatalog.Ore ore, int depth, int tier, double roll, OreWhere where) { Deepest = Math.Max(Deepest, depth); return true; }
}
