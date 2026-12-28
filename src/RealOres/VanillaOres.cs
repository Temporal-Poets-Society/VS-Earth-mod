using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>The list of the game's deposits: without those the real ores replace, and with one hidden deposit per kind for the pick.</summary>
    static class VanillaOres
    {
        /// <summary>The one entry of the list that carries the kinds. It never makes a deposit itself.</summary>
        const string Carrier = "earth:real-ores";

        /// <summary>Takes out the deposits of the real ores, wherever they come from, also those that lie inside another deposit.
        /// Nothing is done to a list that has it done. Returns what it took out.</summary>
        public static List<DepositVariant> TakeOut(GenDeposits gen, IEnumerable<VanillaSpot> spots)
        {
            var codes = spots.SelectMany(s => s.Deposits).ToHashSet(StringComparer.Ordinal);
            var gone = new List<DepositVariant>();
            DepositVariant[] Keep(DepositVariant[] list) => list.Where(v =>
            {
                bool goes = v.Code != null && codes.Contains(v.Code);
                if (goes) gone.Add(v);
                if (v.ChildDeposits != null) v.ChildDeposits = Keep(v.ChildDeposits);
                return !goes;
            }).ToArray();
            gen.Deposits = Keep(gen.Deposits);
            return gone;
        }

        public static bool IsDone(GenDeposits gen) => gen.Deposits.Any(v => v.fromFile == Carrier);

        /// <summary>One hidden deposit per kind: the game asks it what the pick reads. Its handbook page is that of the deposit it replaces.</summary>
        public static void AddForPick(ICoreServerAPI api, GenDeposits gen, RealOreKind[] kinds, IReadOnlyDictionary<string, VanillaSpot> spots, List<DepositVariant> gone, RealOreReader reader)
        {
            var carrier = new DepositVariant { fromFile = Carrier, Code = "earth-real-ores", TriesPerChunk = 0 };
            carrier.InitWithoutGenerator(api);
            carrier.GeneratorInst = new RealOreReading(api, carrier, -1, reader);
            carrier.ChildDeposits = kinds.Select((kind, number) =>
            {
                var replaced = gone.Where(v => v.HandbookPageCode != null && spots[kind.Resource].Deposits.Contains(v.Code)).ToArray();
                var variant = new DepositVariant
                {
                    fromFile = Carrier, Code = kind.Name, TriesPerChunk = 0, WithOreMap = true,
                    HandbookPageCode = (replaced.FirstOrDefault(v => kind.Ore.Contains(v.Code, StringComparison.Ordinal)) ?? replaced.FirstOrDefault())?.HandbookPageCode ?? "gamemechanicinfo-prospecting"
                };
                variant.InitWithoutGenerator(api);
                variant.GeneratorInst = new RealOreReading(api, variant, number, reader);
                return variant;
            }).ToArray();
            gen.Deposits = gen.Deposits.Append(carrier).ToArray();
        }

        /// <summary>The ore maps the game keeps with each region, with the true values instead of the game's own chance.</summary>
        public static void UseMaps(GenDeposits gen, ScatteredSpots spots)
        {
            var kinds = gen.Deposits.First(v => v.fromFile == Carrier).ChildDeposits;
            for (int k = 0; k < kinds.Length; k++) kinds[k].OreMapLayer = new OreMap(spots, k);
        }

        sealed class OreMap : MapLayerBase
        {
            readonly ScatteredSpots spots;
            readonly int kind;
            public OreMap(ScatteredSpots spots, int kind) : base(0) { this.spots = spots; this.kind = kind; }

            public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
            {
                var values = new int[sizeX * sizeZ];
                for (int i = 0; i < values.Length; i++)
                    values[i] = (int)Math.Round(255 * spots.MapAt(kind, (xCoord + i % sizeX) * (double)TerraGenConfig.oreMapScale, (zCoord + i / sizeX) * (double)TerraGenConfig.oreMapScale));
                return values;
            }
        }
    }

    /// <summary>What the pick reads at one column, for all kinds at once: the game asks for one kind after another, so each thread keeps
    /// the column it read last. Safe from any thread.</summary>
    sealed class RealOreReader
    {
        readonly RealOrePlan plan;
        readonly RealOreGround ground;
        /// <summary>The highest block of the rock floor in a column.</summary>
        readonly System.Func<int, int, int> floorTop;
        /// <summary>The kinds by the code the pick knows them by.</summary>
        readonly Dictionary<string, int> kindOf;
        // by number, so that no thread keeps the ores of a closed world alive
        static long lastId;
        readonly long id = Interlocked.Increment(ref lastId);
        sealed class Column { public long Of; public int X, Z; public (double Full, double Blocks)[] Read = Array.Empty<(double, double)>(); }
        [ThreadStatic] static Column last;

        public RealOreReader(RealOrePlan plan, RealOreGround ground, System.Func<int, int, int> floorTop)
        {
            this.plan = plan; this.ground = ground; this.floorTop = floorTop;
            kindOf = Enumerable.Range(0, plan.Kinds.Length).ToDictionary(k => plan.Kinds[k].Name, StringComparer.Ordinal);
        }

        /// <summary>The kinds in one column, by number. It holds until this thread asks for another column.</summary>
        public (double Full, double Blocks)[] At(int x, int z)
        {
            var c = last ??= new Column();
            if (c.Of == id && c.X == x && c.Z == z) return c.Read;
            c.Of = 0;       // not whole while it is filled
            if (c.Read.Length != plan.Kinds.Length) c.Read = new (double, double)[plan.Kinds.Length];
            plan.Reading(x + .5, z + .5, ground, ground.DepthOfFloor(x, z, Math.Max(1, floorTop(x, z))), c.Read);
            c.X = x; c.Z = z; c.Of = id;
            return c.Read;
        }

        /// <summary>What the pick says of one kind: the ore blocks to expect as parts of 1,000 from the ground down, and how full the map is.</summary>
        public (double Ppt, double Factor) Says(int kind, BlockPos pos)
        {
            var (full, blocks) = At(pos.X, pos.Z)[kind];
            return (1000 * blocks / Math.Max(1, pos.Y), full);
        }

        /// <summary>The same for several kinds at one place, by their codes; NaN for a code that is no kind of real ore.</summary>
        public void Says(BlockPos pos, string[] codes, double[] ppt, double[] totalFactor)
        {
            for (int i = 0; i < codes.Length; i++)
                (ppt[i], totalFactor[i]) = kindOf.TryGetValue(codes[i], out int kind) ? Says(kind, pos) : (double.NaN, double.NaN);
        }
    }

    /// <summary>The pick's answer for one kind. The reading is of the whole column, so it is the same from the soil as from the rock.</summary>
    sealed class RealOreReading : DepositGeneratorBase
    {
        readonly int kind;
        readonly RealOreReader reader;
        public RealOreReading(ICoreServerAPI api, DepositVariant variant, int kind, RealOreReader reader) : base(api, variant, null, null) { this.kind = kind; this.reader = reader; }

        public override void GetPropickReading(BlockPos pos, int oreDist, int[] blockColumn, out double ppt, out double totalFactor)
        {
            (ppt, totalFactor) = kind < 0 ? default : reader.Says(kind, pos);
        }

        public override void GenDeposit(IBlockAccessor blockAccessor, IServerChunk[] chunks, int originChunkX, int originChunkZ, BlockPos pos, ref Dictionary<BlockPos, DepositVariant> subDepositsToPlace) { }
        public override float GetMaxRadius() => 0;
        public override void GetYMinMax(BlockPos pos, out double miny, out double maxy) { miny = 0; maxy = 0; }
    }
}
