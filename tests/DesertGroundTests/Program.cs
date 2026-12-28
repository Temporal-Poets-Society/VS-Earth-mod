using EarthMap.Core;
using static EarthMap.Core.DesertGround;

// EA-0251, src/DesertGround: which desert a place is, and where its rock lies bare.
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

Check(KindAt("Leptosols", "Ed") == Kind.SandSea && KindAt("Arenosols", "Us") == Kind.SandSea && KindAt("Arenosols", null) == Kind.SandSea, "wind-blown sand and sandy soil are sand seas");
Check(KindAt("Leptosols", "Au") == Kind.Rocky && KindAt("Arenosols", "Rk") == Kind.Rocky, "thin soil on rock, and sandy soil on mapped rock, are rocky");
Check(KindAt("Calcisols", "Rx") == Kind.SomeRock && KindAt("Gypsisols", "Us") == Kind.SandPlain && KindAt(null, null) == Kind.SandPlain, "other soils: some rock where rock is mapped, else sand");

LocalRelief Place(double height, double relief) => new(100, relief, 0.5, 100 + height);
Check(Standing(Place(10, 5)) == 2 && Math.Abs(Standing(Place(0.2, 0.1)) - 0.1) < 1e-9, "standing is in the land's spreads, and 20 cm on a flat plain is no hill");

// heights spread evenly about their mean: the share of land left bare
double Share(Kind kind, bool edge)
{
    var random = new Random(1); int bare = 0; const int n = 100000;
    for (int i = 0; i < n; i++)
    {
        double standing = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        if (BareRock(kind, standing, edge, random.NextDouble())) bare++;
    }
    return bare / (double)n;
}
Check(Share(Kind.SandSea, true) == 0 && Share(Kind.SandPlain, true) == 0, "no rock in sand seas and sand plains");
Check(Share(Kind.Rocky, false) is > 0.5 and < 0.6, $"rocky desert: just over half bare ({Share(Kind.Rocky, false):0.00})");
Check(Share(Kind.SomeRock, false) is > 0.2 and < 0.3, $"some rock: a quarter bare ({Share(Kind.SomeRock, false):0.00})");
Check(Share(Kind.Rocky, true) > Share(Kind.Rocky, false), "steps are barer at their edge");
Check(!BareRock(Kind.Rocky, -1, true, 1) && BareRock(Kind.Rocky, 1, false, 0), "low ground keeps its sand, high ground is bare, whatever the noise");
Check(BareRock(Kind.Rocky, double.NaN, true, 0) && !BareRock(Kind.Rocky, double.NaN, false, 1) && !BareRock(Kind.SomeRock, double.NaN, true, 1), "without fine heights only a rocky desert's steps are bare");
Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILED");
return failures == 0 ? 0 : 1;
