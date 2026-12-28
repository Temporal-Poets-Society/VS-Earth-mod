using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Feature = EarthMap.PatchVanilla.Feature;

// EA-0424: the grass Earth's land was made with, against the game's own soil code (BlockSoil.tryGetBlockForGrowing).
static partial class Checks
{
    static void PlacedGrassChecks()
    {
        const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
        var grow = typeof(BlockSoil).GetMethod("tryGetBlockForGrowing", any);
        var stage = typeof(BlockSoil).GetField("currentStage", any);
        // a place where the game's own layers have no grassed soil: it answers stage 0 (no map chunk, as for a sand layer)
        var asked = new List<string>();
        var ground = FakeGame.Make<IBlockAccessor>(m => m == "GetClimateAt" ? new ClimateCondition() : null);
        var world = SoilWorld.Make(ground, asked);
        // what the game would turn a block of this stage into; null: it stays
        string Next(int now)
        {
            var soil = new BlockSoil { Code = new AssetLocation("game:soil-low-" + new[] { "none", "verysparse", "sparse", "normal" }[now]) };
            stage.SetValue(soil, now);
            asked.Clear();
            grow.Invoke(soil, new object[] { world, new BlockPos(10, 110, 20, 0) });
            return asked.SingleOrDefault();
        }
        var table = PatchVanilla.Table(NewHandlers());
        var only = Bind(PatchVanilla.UnlessSeasons(Mods(false), table).Where(s => s.Feature == Feature.PlacedGrass));
        try
        {
            Check(only.Pv.On(Feature.PlacedGrass) && only.Lines.Count == 0, "the soil's grass is bound");
            Check(Next(1) == "game:soil-low-none" && Next(2) == "game:soil-low-verysparse", "outside an Earth world the game thins grass as it does alone (" + Next(1) + ", " + Next(2) + ")");
            WorldGenerationContext.Publish(new WorldGenerationContext(null, (TerrainModel)RuntimeHelpers.GetUninitializedObject(typeof(TerrainModel)), new EarthParams(),
                (WorldGenRules)RuntimeHelpers.GetUninitializedObject(typeof(WorldGenRules)), null, null, null));
            for (int now = 0; now <= 3; now++) Check(Next(now) == null, "Earth's soil of grass stage " + now + " stays (" + Next(now) + ")");
            int more = 3;
            PlacedGrass.NeverThinner(1, ref more);
            Check(more == 3, "where the game would have more grass, it still grows over");
        }
        finally
        {
            WorldGenerationContext.Publish(null);
            only.Harmony.UnpatchAll(only.Harmony.Id);
        }
        Check(PatchVanilla.UnlessSeasons(Mods(true), table).Count() == table.Length - 1 && PatchVanilla.UnlessSeasons(Mods(true), table).All(s => s.Feature != Feature.PlacedGrass),
            "with Seasons installed the soil's grass is Seasons', and every other feature stays");

        static IModLoader Mods(bool seasons) => ModsFake.Make(id => seasons && id == "seasons");
    }
}

/// <summary>A world that notes the block it is asked for by code.</summary>
class SoilWorld : DispatchProxy
{
    IBlockAccessor ground;
    List<string> asked;
    public static IWorldAccessor Make(IBlockAccessor ground, List<string> asked)
    {
        var made = Create<IWorldAccessor, SoilWorld>();
        ((SoilWorld)(object)made).ground = ground; ((SoilWorld)(object)made).asked = asked;
        return made;
    }
    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.Name == "get_BlockAccessor") return ground;
        if (method.Name == "GetBlock" && args[0] is AssetLocation code) { asked.Add(code.ToString()); return new Block { Code = code }; }
        return method.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType);
    }
}

class ModsFake : DispatchProxy
{
    System.Func<string, bool> on;
    public static IModLoader Make(System.Func<string, bool> on) { var made = Create<IModLoader, ModsFake>(); ((ModsFake)(object)made).on = on; return made; }
    protected override object Invoke(MethodInfo method, object[] args) => method.Name == "IsModEnabled" ? on((string)args[0]) : null;
}
