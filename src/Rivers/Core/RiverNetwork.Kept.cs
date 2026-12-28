using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EarthMap.Core
{
    // RiverNetwork, part: what the network holds once the world runs (ReleaseStartupData), written to the model cache and
    // read back. The settings come from the world's options as in a build, and the index is built from the pieces.
    public sealed partial class RiverNetwork
    {
        internal void Write(BinaryWriter w)
        {
            w.WriteArray(kept);
            w.WriteArray(fades);
            w.WriteArray(HeadStreams);
            w.WriteArray(reachRapids);
            w.WriteArray(reachSlope);
            w.WriteArray(reachValley);
            w.WriteArray(reachQ);
            w.WriteArray(segFirst);
            w.WriteArray(segLast);
            w.Write(SmoothedReaches);
            w.Write(UnconvergedBasins);
            w.Write(RiversToTheirEnd);
            w.Write(HeadStreamCount);
            w.Write(HeadStreamKm);
            w.Write(Falls.Count);
            foreach (var f in Falls)
            {
                w.Write(f.Name);
                w.Write(f.Reach);
                w.Write(f.Q);
                w.Write(f.X);
                w.Write(f.Z);
                w.Write(f.Drop);
            }
            WritePools(w);
            WriteSegs(w);
        }

        /// <summary>The network <see cref="Write"/> wrote, built with the same options. It has no start-up data
        /// (<see cref="Reaches"/>, <see cref="ReachLine"/>).</summary>
        internal RiverNetwork(EarthGeometry geo, RiverBuildOptions options, BinaryReader r) : this(geo, options)
        {
            kept = r.ReadArray<bool>();
            fades = r.ReadArray<bool>();
            HeadStreams = r.ReadArray<bool>();
            reachRapids = r.ReadArray<bool>();
            reachSlope = r.ReadArray<float>();
            reachValley = r.ReadArray<float>();
            reachQ = r.ReadArray<float>();
            segFirst = r.ReadArray<int>();
            segLast = r.ReadArray<int>();
            SmoothedReaches = r.ReadInt32();
            UnconvergedBasins = r.ReadInt32();
            RiversToTheirEnd = r.ReadInt32();
            HeadStreamCount = r.ReadInt32();
            HeadStreamKm = r.ReadDouble();
            var falls = new List<PlacedFall>();
            for (int n = r.ReadInt32(); n > 0; n--)
                falls.Add(new PlacedFall { Name = r.ReadString(), Reach = r.ReadInt32(), Q = r.ReadDouble(), X = r.ReadDouble(), Z = r.ReadDouble(), Drop = r.ReadInt32() });
            Falls = falls;
            pools = ReadPools(r);
            segs = ReadSegs(r, pools.Length, out widths);
            RiverSpatialIndexBuilder.Build(this, segs, widths, grid);
        }

        void WritePools(BinaryWriter w)
        {
            w.WriteArray(Array.ConvertAll(pools, p => p != null));
            var own = pools.Where(p => p != null).ToArray();
            w.WriteArray(Array.ConvertAll(own, p => p.P0));
            w.WriteArray(Array.ConvertAll(own, p => p.D0));
            w.WriteArray(Array.ConvertAll(own, p => p.Len));
            w.WriteArray(Array.ConvertAll(own, p => p.Next));
            w.WriteArray(Array.ConvertAll(own, p => p.MainIn));
            w.WriteArray(Array.ConvertAll(own, p => p.RapidIn));
            w.WriteArrays(Array.ConvertAll(own, p => p.Drops));
            // (the rapid steps and the heights follow from the rest; they are written for the file's layout alone)
            w.WriteArrays(Array.ConvertAll(own, p => PerStep(p, p.Rapid)));
            w.WriteArrays(Array.ConvertAll(own, p => p.Shape));
            w.WriteArrays(Array.ConvertAll(own, p => PerStep(p, p.Height)));
        }

        static T[] PerStep<T>(Pools p, Func<int, T> of)
        {
            var a = new T[p.Drops.Length];
            for (int i = 0; i < a.Length; i++) a[i] = of(i);
            return a;
        }

        static Pools[] ReadPools(BinaryReader r)
        {
            var has = r.ReadArray<bool>();
            var p0 = r.ReadArray<int>();
            var d0 = r.ReadArray<float>();
            var len = r.ReadArray<double>();
            var next = r.ReadArray<int>();
            var mainIn = r.ReadArray<int>();
            var rapidIn = r.ReadArray<bool>();
            var drops = r.ReadArrays<float>();
            r.ReadArrays<bool>();
            var shape = r.ReadArrays<byte>();
            r.ReadArrays<byte>();
            var pools = new Pools[has.Length];
            int at = 0;
            for (int i = 0; i < pools.Length; i++)
            {
                if (!has[i]) continue;
                pools[i] = new Pools
                {
                    P0 = p0[at], D0 = d0[at], Len = len[at], Next = next[at], MainIn = mainIn[at], RapidIn = rapidIn[at],
                    Drops = drops[at], Shape = shape[at],
                };
                at++;
            }
            return pools;
        }

        // What a piece shares with the one before it in the list (bit for bit), which most do: a course's pieces follow each
        // other. About 15 bytes a piece in the file.
        const byte SameStart = 1, SameQ = 2, SameM1 = 4, SameM2 = 8, SameReach = 16, SameAlong = 32, IsMouth = 64;

        static bool Same(float a, float b) => PieceWidths.Same(a, b);

        void WriteSegs(BinaryWriter w)
        {
            var same = new byte[segs.Length];
            var ends = new float[3 * segs.Length];
            var floats = new List<float>();
            var reaches = new List<int>();
            var last = new Seg();
            float m2Before = 0;
            for (int i = 0; i < segs.Length; i++)
            {
                ref readonly var s = ref segs[i];
                widths.Of(i, in s, out float m1, out float m2);
                byte f = s.Mouth ? IsMouth : (byte)0;
                if (Same(s.X1, last.X2) && Same(s.Z1, last.Z2)) f |= SameStart; else { floats.Add(s.X1); floats.Add(s.Z1); }
                if (Same(s.Q, last.Q)) f |= SameQ; else floats.Add(s.Q);
                if (Same(m1, m2Before)) f |= SameM1; else floats.Add(m1);
                if (Same(m2, m1)) f |= SameM2; else floats.Add(m2);
                if (s.Reach == last.Reach) f |= SameReach; else reaches.Add(s.Reach);
                if (Same(s.S0, last.S0 + last.Len)) f |= SameAlong; else floats.Add(s.S0);
                same[i] = f;
                ends[3 * i] = s.X2;
                ends[3 * i + 1] = s.Z2;
                ends[3 * i + 2] = s.Len;
                last = s;
                m2Before = m2;
            }
            w.WriteArray(same);
            w.WriteArray(ends);
            w.WriteArray(floats.ToArray());
            w.WriteArray(reaches.ToArray());
        }

        /// <summary>The pieces, without their cells (RiverSpatialIndexBuilder sets those).</summary>
        static Seg[] ReadSegs(BinaryReader r, int reachCount, out PieceWidths widths)
        {
            var same = r.ReadArray<byte>();
            var ends = r.ReadArray<float>();
            var floats = r.ReadArray<float>();
            var reaches = r.ReadArray<int>();
            var segs = new Seg[same.Length];
            int nf = 0, nr = 0;
            var last = new Seg();
            float m2 = 0;
            var measured = new PieceWidths.Builder(segs.Length, reachCount);
            for (int i = 0; i < segs.Length; i++)
            {
                byte f = same[i];
                var s = new Seg { X2 = ends[3 * i], Z2 = ends[3 * i + 1], Len = ends[3 * i + 2], Mouth = (f & IsMouth) != 0 };
                if ((f & SameStart) != 0) { s.X1 = last.X2; s.Z1 = last.Z2; } else { s.X1 = floats[nf++]; s.Z1 = floats[nf++]; }
                s.Q = (f & SameQ) != 0 ? last.Q : floats[nf++];
                float m1 = (f & SameM1) != 0 ? m2 : floats[nf++];
                m2 = (f & SameM2) != 0 ? m1 : floats[nf++];
                s.Reach = (f & SameReach) != 0 ? last.Reach : reaches[nr++];
                s.S0 = (f & SameAlong) != 0 ? last.S0 + last.Len : floats[nf++];
                measured.Add(ref s, m1, m2);
                segs[i] = last = s;
            }
            widths = measured.Done();
            return segs;
        }
    }
}