using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using EarthMap.Core;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>Real ores (README.md beside this file), in worlds that save them (<see cref="EarthParams.RealOres"/>): starts the rules,
    /// binds them to the game and reports on them.</summary>
    public sealed class EarthRealOres : ModSystem
    {
        const string SettingsFile = "earth:config/ore-settings.json";

        ICoreServerAPI api;
        EarthRoot root;
        IPassState passes;
        RealOrePlan plan;
        RealOrePlacer placer;
        RealOreReader reader;
        Dictionary<string, VanillaSpot> vanilla;

        internal void Wire(EarthRoot root, IPassState passes) { this.root = root; this.passes = passes; }
        public bool Active => placer != null;

        // after EarthGeology and EarthOres, which sort the game's deposits first, and after the game's own start of its deposits
        public override double ExecuteOrder() => .42;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            this.api = api;
            api.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, InitWorld);
            api.Event.InitWorldGenerator(UseDeposits, "standard");
        }

        /// <summary>(Decision 0083) The server stops before the first chunk of such a world when its ores are off.</summary>
        internal void FeaturesOff(EarthParams p, List<string> off)
        {
            if (p.RealOres > 0 && !Active) off.Add("the real distribution of ores (its line is above)");
        }

        /// <summary>For a new world: Earth's ore settings when the store holds the map of ores as pinned, else null and why.</summary>
        internal static (string Text, string Why) SettingsForNewWorld(IAssetManager assets)
        {
            try
            {
                RealOreLevels.Load(EarthGround.DataFolder);
                string text = assets.TryGet(new AssetLocation(SettingsFile))?.ToText();
                return (text, text == null ? SettingsFile + " is missing (reinstall Earth)" : null);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return (null, e.Message);
            }
        }

        void InitWorld()
        {
            var p = root?.Params;
            if (p?.Enabled != true || p.RealOres < 1 || root.Model == null) return;
            var geology = api.ModLoader.GetModSystem<EarthGeology>();
            if (geology?.Active != true || !geology.HookState.DepositColumns)
            {
                Mod.Logger.Error("Earth real ores need regional rock and Earth's hook after the game's deposits; one of them is off this session.");
                return;
            }
            try
            {
                Start(p, geology);
                TakeAndAdd();
                geology.AfterDepositLayers -= Place; geology.AfterDepositLayers += Place;
                ReadThroughSoil();
                Mod.Logger.Notification("Earth real ores, rules {0}: {1} kinds of deposit, {2} known places.", p.RealOres, plan.Kinds.Length, plan.Fields.Count);
            }
            catch (Exception e) { placer = null; Mod.Logger.Error("Earth real ores are off this session after an error. {0}", e); }
        }

        void Start(EarthParams p, EarthGeology geology)
        {
            var kinds = api.Assets.GetMany("config/ore-types/", "earth").Where(a => a.Location.Path.EndsWith(".json", StringComparison.Ordinal)).Select(a => RealOreKind.Read(a.Location.GetName().Split('.')[0], a.ToText())).ToArray();
            vanilla = VanillaSpot.Read(Asset("ore-vanilla-spots.json").ToText());
            var world = new RealOreWorld(p.RealOreSettings, p.NoiseSeed, root.Model, kinds, vanilla, EarthGround.DataFolder, Asset, api.World, geology.RegionalRock, passes.RockFloorTop);
            plan = world.Plan;
            var blocks = world.Blocks;
            if (blocks.Missing.Count > 0) Mod.Logger.Warning("Earth real ores: no block for {0}; those rocks stay rock.", string.Join(", ", blocks.Missing));
            // before anything is taken out: an ore that no kind lays would be gone from the world
            var gone = VanillaSpot.NotReplaced(vanilla, plan.Kinds.Where((_, k) => blocks.Has(k)));
            if (gone.Length > 0) throw new InvalidOperationException("no kind of deposit lays " + string.Join(", ", gone) + " (a file of config/ore-types or its blocks are missing)");
            var limited = plan.Limited.ToArray();
            if (limited.Length > 0) Mod.Logger.Warning("Earth real ores: the settings ask for more than is ever laid of {0}; they get the most.", string.Join(", ", limited));
            reader = new RealOreReader(plan, world.Ground, (x, z) => passes.RockFloorTop(x, z, null));
            placer = world.Placer;
        }

        IAsset Asset(string name) => api.Assets.TryGet(new AssetLocation("earth:config/" + name)) ?? throw new InvalidOperationException("earth:config/" + name + " is missing");

        /// <summary>The game's deposits without those the real ores replace: at the start, and again when the game has read its list anew.</summary>
        void UseDeposits()
        {
            if (!Active) return;
            try { TakeAndAdd(); }
            catch (Exception e) { Mod.Logger.Error("Earth real ores: the game's own ores could not be taken out again; new chunks get both. {0}", e); }
        }

        void TakeAndAdd()
        {
            var gen = api.ModLoader.GetModSystem<GenDeposits>();
            if (!VanillaOres.IsDone(gen)) VanillaOres.AddForPick(api, gen, plan.Kinds, vanilla, VanillaOres.TakeOut(gen, vanilla.Values), reader);
            VanillaOres.UseMaps(gen, plan.Spots);
        }

        void Place(IChunkColumnGenerateRequest request)
        {
            try { placer?.Place(request); }
            catch (Exception e) { passes.FailedPass("real ores", request.Chunks, request.ChunkX, request.ChunkZ, e); }
        }

        /// <summary>(EA-0223) Earth's ground lies metres deep on the rock: the pick reads from soil, sand, gravel and clay too.</summary>
        void ReadThroughSoil()
        {
            foreach (var block in api.World.Blocks)
            {
                if (block?.Code == null || block.BlockMaterial is not (EnumBlockMaterial.Soil or EnumBlockMaterial.Sand or EnumBlockMaterial.Gravel)) continue;
                var own = block.Attributes?.Token as JObject;
                var token = own == null ? new JObject() : (JObject)own.DeepClone();
                token["propickable"] = true;
                block.Attributes = new JsonObject(token);
            }
        }

        /// <summary>What the pick reads of each of these kinds at a place (<see cref="RealOreReader.Says(BlockPos, string[], double[], double[])"/>); false without real ores.</summary>
        internal bool Readings(BlockPos pos, string[] codes, double[] ppt, double[] totalFactor)
        {
            if (!Active) return false;
            reader.Says(pos, codes, ppt, totalFactor);
            return true;
        }

        /// <summary>For /earth ores: the nearest known places, and what the rules expect in this column.</summary>
        public string Describe(double x, double z)
        {
            const int Places = 5;
            var says = new StringBuilder("Real ores. Nearest known places:");
            foreach (var (place, kinds, px, pz, away) in plan.Fields.Nearest(root.Model.Geometry.WrapX(x), z, Places))
                says.Append(CultureInfo.InvariantCulture, $"\n  {place.Name}: {string.Join(", ", kinds.Select(k => plan.Kinds[k].Name))}, {away:N0} blocks away at x {px - api.World.DefaultSpawnPosition.X:0}, z {pz - api.World.DefaultSpawnPosition.Z:0}");
            says.Append("\nHere, by kind: how full its map is, and the ore blocks to expect in the column:");
            var read = reader.At((int)Math.Floor(x), (int)Math.Floor(z));
            for (int k = 0; k < read.Length; k++)
                if (read[k].Full > 0) says.Append(CultureInfo.InvariantCulture, $"\n  {plan.Kinds[k].Name}: {read[k].Full:P0}, {read[k].Blocks:0.##}");
            return says.Append("\nLaid this session: ").Append(placer.Laid()).ToString();
        }
    }
}
