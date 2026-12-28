using System;
using System.Linq;
using System.Threading;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>Into the ground: turns the right rock of a new chunk into the ore of the bodies that reach into it.</summary>
    sealed class RealOrePlacer
    {
        const int Chunk = 32;
        readonly RealOrePlan plan;
        readonly RealOreBlocks blocks;
        readonly RealOreGround ground;
        /// <summary>The highest block of the rock floor in a column: nothing is dug there.</summary>
        readonly System.Func<int, int, IMapChunk, int> floorTop;
        /// <summary>The ore blocks laid this session, by kind.</summary>
        readonly long[] laid;

        public RealOrePlacer(RealOrePlan plan, RealOreBlocks blocks, RealOreGround ground, System.Func<int, int, IMapChunk, int> floorTop)
        { this.plan = plan; this.blocks = blocks; this.ground = ground; this.floorTop = floorTop; laid = new long[plan.Kinds.Length]; }

        public void Place(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Chunk, z0 = request.ChunkZ * Chunk, highest = request.Chunks.Length * Chunk - 1;
            int[] floors = null, tops = null;
            foreach (var body in plan.Reaching(request.ChunkX, request.ChunkZ, ground))
            {
                if (floors == null) (tops, floors) = Columns(request);
                long placed = 0;
                int x1 = Math.Max(x0, (int)Math.Floor(body.X - body.Reach)), x2 = Math.Min(x0 + Chunk - 1, (int)Math.Ceiling(body.X + body.Reach));
                int z1 = Math.Max(z0, (int)Math.Floor(body.Z - body.Reach)), z2 = Math.Min(z0 + Chunk - 1, (int)Math.Ceiling(body.Z + body.Reach));
                for (int z = z1; z <= z2; z++)
                    for (int x = x1; x <= x2; x++)
                    {
                        int column = (z - z0) * Chunk + x - x0, top = tops[column];
                        for (int y = Math.Min(top - body.Top, highest), end = Math.Max(floors[column] + 1, top - body.Bottom); y >= end; y--)
                        {
                            var data = request.Chunks[y / Chunk].Data;
                            int index = y % Chunk * Chunk * Chunk + column;
                            var rock = blocks.Of(body.Kind, data.GetBlockIdUnsafe(index));
                            if (rock == null) continue;
                            var part = body.At(x, z, top - y);
                            if (part == RealOreBody.Part.Ore)
                            {
                                data.SetBlockUnsafe(index, rock.Ores[rock.Grade(body.Grade)]);
                                placed++;
                            }
                            else if (part == RealOreBody.Part.Rest && rock.Rests[rock.Grade(body.Grade)] is > 0 and int rest) data.SetBlockUnsafe(index, rest);
                        }
                    }
                Interlocked.Add(ref laid[body.Kind], placed);
            }
        }

        /// <summary>For each column the block that depths count from, and the highest block of the rock floor.</summary>
        (int[] Tops, int[] Floors) Columns(IChunkColumnGenerateRequest request)
        {
            var map = request.Chunks[0].MapChunk;
            int[] tops = new int[Chunk * Chunk], floors = new int[Chunk * Chunk];
            for (int i = 0; i < floors.Length; i++)
            {
                int x = request.ChunkX * Chunk + i % Chunk, z = request.ChunkZ * Chunk + i / Chunk;
                tops[i] = map.WorldGenTerrainHeightMap[i] - ground.IceOn(x, z);
                floors[i] = Math.Max(1, floorTop(x, z, map));
            }
            return (tops, floors);
        }

        /// <summary>The ore laid this session, for the command.</summary>
        public string Laid() => string.Join(", ", laid.Select((n, k) => (Name: plan.Kinds[k].Name, Blocks: Interlocked.Read(ref laid[k]))).Where(k => k.Blocks > 0)
            .OrderByDescending(k => k.Blocks).Select(k => k.Name + " " + k.Blocks.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
    }
}
