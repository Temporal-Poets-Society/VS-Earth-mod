using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace EarthMap.Core
{
    /// <summary>Whole arrays of plain values in a BinaryWriter's file, as they lie in memory (the model cache's: a file is only
    /// read by the build and the platform that wrote it). A length that doesn't fit the file is an InvalidDataException.</summary>
    internal static class BinaryArrays
    {
        /// <summary>The array's length (-1: null) and its values.</summary>
        public static void WriteArray<T>(this BinaryWriter w, T[] a) where T : unmanaged
        {
            w.Write(a?.Length ?? -1);
            if (a != null) w.Write(MemoryMarshal.AsBytes<T>(a));
        }

        public static T[] ReadArray<T>(this BinaryReader r) where T : unmanaged
        {
            int n = r.ReadInt32();
            if (n == -1) return null;
            if (n == 0) return Array.Empty<T>();
            if (n < 0 || n > (r.BaseStream.Length - r.BaseStream.Position) / Unsafe.SizeOf<T>()) throw new InvalidDataException("an array beyond the file");
            var a = new T[n];
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes<T>(a));
            return a;
        }

        /// <summary>An array of arrays (any of them null): the lengths, then every value in one run.</summary>
        public static void WriteArrays<T>(this BinaryWriter w, T[][] a) where T : unmanaged
        {
            var lengths = new int[a.Length];
            int total = 0;
            for (int i = 0; i < a.Length; i++)
            {
                lengths[i] = a[i]?.Length ?? -1;
                total += Math.Max(0, lengths[i]);
            }
            var all = new T[total];
            int at = 0;
            foreach (var one in a)
            {
                if (one == null) continue;
                one.CopyTo(all, at);
                at += one.Length;
            }
            w.WriteArray(lengths);
            w.WriteArray(all);
        }

        public static T[][] ReadArrays<T>(this BinaryReader r) where T : unmanaged
        {
            var lengths = r.ReadArray<int>();
            var all = r.ReadArray<T>();
            var a = new T[lengths.Length][];
            int at = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int n = lengths[i];
                if (n < 0) continue;
                if (n > all.Length - at) throw new InvalidDataException("arrays beyond their values");
                a[i] = n == 0 ? Array.Empty<T>() : all.AsSpan(at, n).ToArray();
                at += n;
            }
            return a;
        }
    }
}