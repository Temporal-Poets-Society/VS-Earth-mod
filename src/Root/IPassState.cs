using System;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>Callbacks can outlive a session, so all but Guarded use the static path instead of the held registrar.</summary>
    internal interface IPassState
    {
        ChunkColumnGenerationDelegate Guarded(string pass, Action<IChunkColumnGenerateRequest> handler);
        void FailedPass(string pass, IServerChunk[] chunks, int chunkX, int chunkZ, Exception e);
        void ThrowIfRefusedChunk(IServerChunk[] chunks, int chunkX, int chunkZ);
        int RockFloorTop(int x, int z, IMapChunk mapChunk);
        /// <summary>The server stops before its game runs.</summary>
        bool StoppingBeforeRunning { get; }
        ICurrent Current { get; }

        /// <summary>Reads one registrar consistently even if the running world changes between member calls.</summary>
        internal interface ICurrent
        {
            bool Active { get; }
            TerrainModel Model { get; }
            ICoreServerAPI Api { get; }
            /// <summary>Whether a road crosses the box [x0, x1] x [z0, z1], where no structure may stand.</summary>
            bool BlocksStructure(double x0, double z0, double x1, double z1);
            /// <summary>The world's noise seed, for the tree pick's position hashes.</summary>
            long NoiseSeed { get; }
            RegionalTreeCatalog RegionalTrees { get; }
            RegionalTreeCatalog DesertTreeRanges { get; }
            bool TraceTreeSelections { get; }
            /// <summary>Whether a road's verge keeps trees off this column.</summary>
            bool TreesOff(int x, int z);
            /// <summary>The column sites, looked up on first use (null where the water table is off).</summary>
            IColumnSites WaterTable { get; }
            ILogger Logger { get; }
        }
    }
}
