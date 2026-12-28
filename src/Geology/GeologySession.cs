using System;
using System.Collections.Generic;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// The rock of this world as <see cref="GeologySetup"/> made it at the world's start (decision 0109): the rules, their
    /// version's mechanics bound to the world (<see cref="RockWorld"/>), the blocks, the ground columns and the ore layers,
    /// and the passes and queries that read them. Fixed once the setup has finished; the world-generation threads share it.
    /// Each session has its own number (<see cref="Id"/>): a per-thread cache remembers the number it was made for, so a new
    /// world start invalidates them all without the threads holding on to an old world.
    /// </summary>
    sealed class GeologySession : GroundPass.ISession
    {
        internal interface ILayers : GroundHostColumns.IRecorder
        {
            OreLayers Rules { get; }
            void Apply(IServerChunk[] chunks, int chunkX, int chunkZ);
            void Release(IServerChunk[] chunks, int chunkX, int chunkZ);
            void Unbind();
            string RockName(int id);
            void Reading(DiscDepositGenerator gen, BlockPos pos, int floor, ref int[] blockColumn);
        }

        internal interface IDeposits
        {
            bool Decides(DepositVariant variant);
            bool Allow(IServerChunk[] chunks, int chunkX, int chunkZ, BlockPos pos, DepositVariant variant, IBlockAccessor blockAccessor, ref Dictionary<BlockPos, DepositVariant> subDeposits);
            void MaskSaltMap(IMapRegion region, int regionX, int regionZ);
        }

        static int sessions;
        public readonly int Id = System.Threading.Interlocked.Increment(ref sessions);
        public readonly ICoreServerAPI Api;
        public readonly EarthParams Params;
        public readonly RockWorld Rock;
        public readonly RockBlocks Blocks;
        public readonly TerrainModel Model;
        public RegionalGeologyCatalog Catalog => Rock.Catalog;
        public int Version => Rock.Catalog.Version;
        public long Seed => Rock.Seed;
        /// <summary>The world's top block (y).</summary>
        public readonly int MapTop;
        /// <summary>The world's ground rules (EarthParams.GroundColumns).</summary>
        public readonly int GroundRules;
        /// <summary>Ground columns (EarthParams.GroundColumns), null when off.</summary>
        public EarthGround Ground { get; private set; }
        /// <summary>0060: ores in their ground layer (EarthParams.OreLayers), null when off.</summary>
        public ILayers Layers { get; private set; }
        /// <summary>vanilla's bauxite block where the strata pass treats vanilla's bauxite strata as ordinary rock (ground rules 2,
        /// EA-0062, whose bauxite came from their layer deposits; real bauxite, bauxite rules 1, decision 0119); 0: kept (also
        /// under ground columns when the world chose vanilla's bauxite).</summary>
        public int StrataBauxite { get; private set; }
        /// <summary>Real bauxite (bauxite rules 1, decision 0119): the deposit catalogue's bauxite bodies, laid after the deposit
        /// pass; null in other worlds.</summary>
        public BauxiteDeposits BauxiteDeposits { get; private set; }
        /// <summary>Real bauxite (EA-0225): Earth's aluminosilicate deposits start in regional rock (DepositFilter).</summary>
        public bool RockAluminosilicates { get; private set; }

        public readonly StrataPass Strata;
        public readonly CoverPass Cover;
        public readonly GroundPass GroundPass;
        public readonly IDeposits Deposits;
        public readonly RockQueries Queries;
        public readonly GeologyReport Report;

        int GroundPass.ISession.Id => Id;
        TerrainModel GroundPass.ISession.Model => Model;
        RockBlocks GroundPass.ISession.Blocks => Blocks;
        RockWorld GroundPass.ISession.Rock => Rock;
        int GroundPass.ISession.GroundRules => GroundRules;
        GroundHostColumns.IRecorder GroundPass.ISession.Recorder => Layers;

        public GeologySession(ICoreServerAPI api, EarthParams p, TerrainModel model, RockWorld rock, RockBlocks blocks, System.Func<GeologySession, GeologySession.IDeposits> newDeposits, System.Func<int, int, bool> craterCarves)
        {
            Api = api; Params = p; Model = model; Rock = rock; Blocks = blocks;
            MapTop = api.WorldManager.MapSizeY - 1;
            GroundRules = p.GroundColumns;
            Strata = new StrataPass(this);
            Cover = new CoverPass(this);
            GroundPass = new GroundPass(this, craterCarves);
            Deposits = newDeposits(this);
            Queries = new RockQueries(this);
            Report = new GeologyReport(this);
        }

        /// <summary>Setup only: the ground columns and what they bring (the strata pass's bauxite under them, the ore layers).</summary>
        public void SetGround(EarthGround ground, int strataBauxite) { Ground = ground; StrataBauxite = strataBauxite; }
        public void SetLayers(ILayers layers) { Layers = layers; }
        /// <summary>Setup only: the world's bauxite choice (bauxite rules 1, decision 0119), after the ground columns: what the
        /// strata pass does with vanilla's bauxite strata, real bauxite's bodies and the aluminosilicates in regional rock.</summary>
        public void SetBauxite(int strataBauxite, BauxiteDeposits deposits, bool rockAluminosilicates)
        {
            StrataBauxite = strataBauxite; BauxiteDeposits = deposits; RockAluminosilicates = rockAluminosilicates;
        }

        /// <summary>The rules' sample for a world column, warped (<see cref="RockWorld.Sample"/>).</summary>
        public GeologySample SampleAt(double x, double z, out EarthGeometry.GeoPos original) => Rock.Sample(x, z, out original);

        /// <summary>Whether ground columns own this column's ground.</summary>
        public bool GroundOwns(in GeologySample s, double lat, double lon) => Ground != null && !s.OutsideEarth && Ground.Covers(lat, lon);

        /// <summary>The 1024 samples of a chunk column, computed once per thread and chunk: the strata and soil passes read the
        /// same ones. VS 1.22.7 runs each world-gen pass on its own thread (ServerSystemSupplyChunks), so a pass on another
        /// thread (the deposit pass, a rebuilt layer table) computes its own.</summary>
        public ChunkSamples Columns(int chunkX, int chunkZ)
        {
            var c = chunkSamples ??= new ChunkSamples();
            if (c.Session == Id && c.ChunkX == chunkX && c.ChunkZ == chunkZ) return c;
            c.Session = 0;
            int cx = chunkX * 32, cz = chunkZ * 32;
            for (int z = 0; z < 32; z++) for (int x = 0; x < 32; x++)
            {
                int k = z * 32 + x;
                c.Samples[k] = SampleAt(cx + x, cz + z, out var geo);
                c.Lat[k] = geo.Lat; c.Lon[k] = geo.Lon;
            }
            c.ChunkX = chunkX; c.ChunkZ = chunkZ; c.Session = Id;
            return c;
        }
        [ThreadStatic] static ChunkSamples chunkSamples;
    }

    /// <summary>A chunk column's samples and their unwarped latitude and longitude, index z * 32 + x.</summary>
    sealed class ChunkSamples
    {
        public int Session;
        public int ChunkX, ChunkZ;
        public readonly GeologySample[] Samples = new GeologySample[1024];
        public readonly double[] Lat = new double[1024], Lon = new double[1024];
    }
}
