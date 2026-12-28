using System;
using System.Buffers;

namespace EarthMap.Core
{
    /// <summary>Room to unpack one species' range at a time, lent for one question and given back: a question about every species
    /// would otherwise leave 94 MB for the garbage collector. Not for several threads at once.</summary>
    internal sealed class RangeWorkspace : IDisposable
    {
        byte[] parts, steps;

        public byte[] Parts(int size) => Room(ref parts, size);
        public byte[] Steps(int size) => Room(ref steps, size);

        static byte[] Room(ref byte[] room, int size)
        {
            if (room != null && room.Length >= size) return room;
            Return(ref room);
            return room = ArrayPool<byte>.Shared.Rent(size);
        }

        static void Return(ref byte[] room)
        {
            if (room != null) ArrayPool<byte>.Shared.Return(room);
            room = null;
        }

        public void Dispose() { Return(ref parts); Return(ref steps); }
    }
}
