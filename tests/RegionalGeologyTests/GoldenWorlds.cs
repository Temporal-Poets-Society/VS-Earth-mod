using EarthMap.Core;

/// <summary>
/// A world the geology checks sample: a real 2.x world the Earth menu makes (RealFixture, tests/RealWorlds), its size,
/// height and sea level from the creation choices, its params from WorldParamsBuilder and its model from
/// EarthParams.BuildModel (EA-0119, Codex's reviews of a87bf928 and c14ca61b). Until then a bare TerrainModel with every
/// rules number at 0 on hand-made layouts.
/// </summary>
sealed class GoldenWorld
{
    public string Name;
    public int W, L, MapHeight, Sea, Count;
    public long Seed;
    public double Width;
    public RealWorld World;

    public static GoldenWorld Of(string root, EarthData data, RealFixture f)
    {
        var w = RealWorlds.NewParams(root, data, f);
        return new GoldenWorld { Name = f.Name, W = w.Width, L = w.Length, MapHeight = w.Height, Sea = w.SeaLevel, Seed = f.Seed, Width = f.ContactWidth, Count = f.Count, World = w };
    }

    public TerrainModel Build(EarthData data) => RealWorlds.Model(World, data);
}

static class GoldenWorlds
{
    public static readonly int[] Depths = FixtureValues.Depths;

    /// <summary>Deterministic positions; a third of them biased to land-rich latitudes 60S..75N.</summary>
    public static void Position(GoldenWorld w, int i, out int x, out int z) => FixtureValues.Position(w.Name, w.W, w.L, i, out x, out z);
}
