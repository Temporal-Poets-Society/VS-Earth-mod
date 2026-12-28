using System;
using System.Buffers.Binary;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>
    /// Ore layers 6 (EA-0294): the top and water each ground column was built on, kept in the map chunk's mod data from the
    /// ground pass until the chunk's deposit pass is done. A host-column table rebuilt in between (evicted, or after a restart)
    /// reads these instead of the chunk as later passes left it, so it equals the table the ground pass kept.
    /// </summary>
    static class GroundSeen
    {
        const string Key = "earth:groundseen";
        const int Columns = 1024, WaterBit = 0x8000, TopMask = 0x7FFF;

        public static ushort Pack(int top, bool water) => (ushort)(top & TopMask | (water ? WaterBit : 0));
        public static int Top(ushort seen) => seen & TopMask;
        public static bool Water(ushort seen) => (seen & WaterBit) != 0;

        public static void Write(IMapChunk map, ushort[] seen)
        {
            var bytes = new byte[Columns * 2];
            for (int k = 0; k < Columns; k++) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(k * 2), seen[k]);
            map.SetModdata(Key, bytes);
        }

        /// <summary>The ground pass's view of the chunk column, null when there is none (another world, or its deposit pass is done).</summary>
        public static ushort[] Read(IMapChunk map)
        {
            var bytes = map?.GetModdata(Key);
            if (bytes == null || bytes.Length != Columns * 2) return null;
            var seen = new ushort[Columns];
            for (int k = 0; k < Columns; k++) seen[k] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(k * 2));
            return seen;
        }

        public static void Forget(IMapChunk map) => map?.RemoveModdata(Key);
    }
}
