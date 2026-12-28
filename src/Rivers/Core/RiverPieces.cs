using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace EarthMap.Core
{
    // RiverNetwork, part: how the laid-out courses lie in memory. A 1:10 world holds some 12.5 million pieces and as many
    // again in the streams layer's squares, so each byte of a piece is some 12 MB of every server. None of these types knows
    // the network.
    public sealed partial class RiverNetwork
    {
        /// <summary>A straight piece of a course. World Map reads X1, Z1, X2, Z2 and Q by name.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct Seg
        {
            /// <remarks>(T-L8, code review 14 November 2026) Floats: a block position from 2^21 (2,097,152) blocks on is
            /// kept to 0.25 block, from 2^22 to 0.5 block. With the ring's x, that is east of about 17.6° E at 1:10 and 18.4° E
            /// at 1:5. A course's line moves by at most that; a column's water, width and bed round to whole blocks with
            /// noise of a block, so the snap is not seen. Kept as floats: the segments' memory and every saved world's
            /// rivers.</remarks>
            public float X1, Z1, X2, Z2, Q, Len;
            /// <summary>The distance along the reach at the piece's start.</summary>
            public float S0;
            int reach;
            // how many cells the influence reaches beyond the piece's own on each side
            byte west, north, east, south;

            /// <summary>A cell is so many blocks wide.</summary>
            public const double Cell = 128;
            const int MouthBit = 1 << 31, OwnStartBit = 1 << 30;

            public int Reach
            {
                readonly get => reach & ~(MouthBit | OwnStartBit);
                set => reach = value & ~(MouthBit | OwnStartBit) | reach & (MouthBit | OwnStartBit);
            }
            /// <summary>Prolongs a river mouth out to open water (the river data can stop short of the coastline).</summary>
            public bool Mouth
            {
                readonly get => (reach & MouthBit) != 0;
                set => reach = value ? reach | MouthBit : reach & ~MouthBit;
            }
            /// <summary>Its measured width at its start is not the piece before's at its end (<see cref="PieceWidths"/>).</summary>
            public bool OwnStart
            {
                readonly get => (reach & OwnStartBit) != 0;
                set => reach = value ? reach | OwnStartBit : reach & ~OwnStartBit;
            }

            // Membership in the original 128-block grid is part of query semantics:
            // Nearest's second pass blends only the segments in that exact cell.
            public readonly int CellX0 => Cells[0];
            public readonly int CellZ0 => Cells[1];
            public readonly int CellX1 => ~Cells[2];
            public readonly int CellZ1 => ~Cells[3];

            /// <summary>The cells its influence reaches as (first X, first Z, ~last X, ~last Z): each number is smaller the further
            /// it reaches, so that one comparison tells whether it meets a <see cref="CellWindow"/>.</summary>
            public readonly Vector128<int> Cells
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get
                {
                    var beyond = Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<uint>(ref Unsafe.AsRef(in west))).AsByte();
                    return OwnCells - Vector128.WidenLower(Vector128.WidenLower(beyond)).AsInt32();
                }
            }

            public readonly Vector128<float> Ends
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get => Vector128.LoadUnsafe(ref Unsafe.AsRef(in X1));
            }

            /// <summary>Whole numbers as int: from .NET 9 on, ConvertToInt32 also looks for NaN and overflow, which a cell never is.</summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static Vector128<int> Whole(Vector128<float> v) =>
                Sse2.IsSupported ? Sse2.ConvertToVector128Int32WithTruncation(v) : Vector128.ConvertToInt32(v);

            /// <summary>The cells its two ends lie in, as <see cref="Cells"/> has them.</summary>
            readonly Vector128<int> OwnCells
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get
                {
                    var cells = Whole(Vector128.Floor(Ends * (float)(1 / Cell)));
                    var last = Vector128.Create(0, 0, -1, -1);
                    return Vector128.Min(cells ^ last, Vector128.Shuffle(cells, Vector128.Create(2, 3, 0, 1)) ^ last);
                }
            }

            /// <summary>Sets the cells an influence of r blocks round the piece reaches (at most 255 cells beyond its own).</summary>
            public void SetCells(double r)
            {
                var own = OwnCells;
                west = checked((byte)(own[0] - (int)Math.Floor((Math.Min(X1, X2) - r) / Cell)));
                north = checked((byte)(own[1] - (int)Math.Floor((Math.Min(Z1, Z2) - r) / Cell)));
                east = checked((byte)((int)Math.Floor((Math.Max(X1, X2) + r) / Cell) - ~own[2]));
                south = checked((byte)((int)Math.Floor((Math.Max(Z1, Z2) + r) / Cell) - ~own[3]));
            }
        }

        /// <summary>A place to look round, to leave out the pieces that lie clearly beyond a distance of it.</summary>
        readonly struct Place
        {
            readonly Vector128<float> at;
            /// <summary>More than the floats of <see cref="NearBox"/> can be off by.</summary>
            readonly double slack;
            public Place(double x, double z)
            {
                at = Vector128.Create((float)x, (float)z, (float)x, (float)z);
                slack = 1 + Math.Max(Math.Abs(x), Math.Abs(z)) / (1 << 21);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public NearBox Within(double e)
            {
                var side = Vector128.Create((float)(e + slack));
                return new NearBox(at - side, at + side);
            }
        }

        /// <summary>The square of a distance round a <see cref="Place"/>, a little wider.</summary>
        readonly struct NearBox
        {
            readonly Vector128<float> least, most;
            public NearBox(Vector128<float> least, Vector128<float> most)
            {
                this.least = least;
                this.most = most;
            }

            /// <summary>Both ends lie on the far side of one of the square's sides (never with a NaN).</summary>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Misses(in Seg s)
            {
                var ends = s.Ends;
                var turned = Vector128.Shuffle(ends, Vector128.Create(2, 3, 0, 1));
                var before = Vector128.LessThan(ends, least) & Vector128.LessThan(turned, least);
                var beyond = Vector128.GreaterThan(ends, most) & Vector128.GreaterThan(turned, most);
                return (before | beyond).ExtractMostSignificantBits() != 0;
            }
        }

        /// <summary>A range of cells (all inclusive), to find the pieces that meet it.</summary>
        readonly struct CellWindow
        {
            /// <summary>The furthest a piece may begin, and (inverted, as <see cref="Seg.Cells"/>) the least it must reach.</summary>
            readonly Vector128<int> limits;
            readonly int cx0, cx1, cz0, cz1, span;
            public CellWindow(int cx0, int cx1, int cz0, int cz1, int span)
            {
                limits = Vector128.Create(cx1, cz1, ~cx0, ~cz0);
                (this.cx0, this.cx1, this.cz0, this.cz1, this.span) = (cx0, cx1, cz0, cz1, span);
            }

            /// <summary>The same window for the runs of bucket (bx, bz).</summary>
            public PieceRun.Window In(int bx, int bz) => new PieceRun.Window(cx0, cx1, cz0, cz1, bx * span, bz * span);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Meets(in Seg s) => !Vector128.GreaterThanAny(s.Cells, limits);
        }

        /// <summary>
        /// Channel rules 1 (0063): the rivers' measured half width (blocks; RiverReach.Width) at each piece's start and end, 0
        /// where it has none (the flow's width there). Apart from the pieces, since a streams layer's network has none. A piece
        /// starts as wide as the piece before it in the list ends, but for one in twenty (a reach's first): those have their
        /// start in a table by reach, or, where a reach has two (cut by the seam), in a list.
        /// </summary>
        internal sealed class PieceWidths
        {
            readonly float[] ends, startOfReach;
            /// <summary>The starts startOfReach has no room for (NaN there), by piece; null without any.</summary>
            readonly Dictionary<int, float> listed;
            /// <summary>The widest of them all; 0 without any.</summary>
            public readonly float Widest;

            PieceWidths(float[] ends, float[] startOfReach, Dictionary<int, float> listed)
            {
                this.ends = ends;
                this.startOfReach = startOfReach;
                this.listed = listed;
                foreach (float w in ends ?? Array.Empty<float>()) Widest = Math.Max(Widest, w);
                foreach (float w in startOfReach ?? Array.Empty<float>()) if (w > Widest) Widest = w;
                if (listed != null) foreach (float w in listed.Values) Widest = Math.Max(Widest, w);
            }

            /// <summary>The same float, bit for bit.</summary>
            public static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

            public long Bytes => ends == null ? 0 : 4L * (ends.Length + startOfReach.Length) + 32L * (listed?.Count ?? 0);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Of(int i, in Seg s, out float start, out float end)
            {
                if (ends == null) { start = end = 0; return; }
                end = ends[i];
                start = s.OwnStart ? OwnStart(i, s.Reach) : i > 0 ? ends[i - 1] : 0;
            }

            float OwnStart(int i, int reach) => float.IsNaN(startOfReach[reach]) ? listed[i] : startOfReach[reach];

            /// <summary>Takes the pieces' widths one by one, in the pieces' order.</summary>
            public sealed class Builder
            {
                readonly int pieces, reaches;
                float[] ends, startOfReach;
                Dictionary<int, float> listed;
                /// <summary>The piece whose start stands in the table, by reach (-1: none).</summary>
                int[] pieceOf;
                int at;

                public Builder(int pieces, int reaches)
                {
                    this.pieces = pieces;
                    this.reaches = reaches;
                }

                /// <summary>The next piece's widths; marks the piece where its start is its own.</summary>
                public void Add(ref Seg s, float start, float end)
                {
                    int i = at++;
                    if (ends == null)
                    {
                        if (Same(start, 0) && Same(end, 0)) return;
                        ends = new float[pieces];
                        startOfReach = new float[reaches];
                        pieceOf = new int[reaches];
                        Array.Fill(pieceOf, -1);
                    }
                    ends[i] = end;
                    if (Same(start, i > 0 ? ends[i - 1] : 0)) return;
                    s.OwnStart = true;
                    int r = s.Reach;
                    if (pieceOf[r] < 0 && !float.IsNaN(start))
                    {
                        pieceOf[r] = i;
                        startOfReach[r] = start;
                        return;
                    }
                    listed ??= new Dictionary<int, float>();
                    if (pieceOf[r] >= 0 && !float.IsNaN(startOfReach[r])) listed[pieceOf[r]] = startOfReach[r];
                    pieceOf[r] = i;
                    startOfReach[r] = float.NaN;
                    listed[i] = start;
                }

                public PieceWidths Done() => new PieceWidths(ends, startOfReach, listed);
            }
        }

        /// <summary>
        /// Some pieces of a bucket of the index that follow each other in the list, and the box of the cells they reach in that
        /// bucket: one look tells whether any of them can meet a window. The box is counted from the bucket's first cell, up to
        /// 255; further ones count as 255, on both sides of the comparison, so a run that meets the window is never left out.
        /// </summary>
        internal readonly struct PieceRun
        {
            /// <summary>The most pieces in a run: at 1:10 some 200 blocks of a river, less than two cells.</summary>
            public const int Most = 16;
            const int Furthest = 255;

            public readonly int First;
            public readonly byte Count;
            readonly byte x0, z0, x1, z1;
            public int End => First + Count;

            /// <summary>The run of these pieces, in a bucket that begins at cell (x, z) and is span cells wide.</summary>
            public PieceRun(Seg[] segs, int first, int count, int x, int z, int span)
            {
                First = first;
                Count = checked((byte)count);
                int minX = span - 1, minZ = span - 1, maxX = 0, maxZ = 0;
                for (int i = first; i < first + count; i++)
                {
                    ref readonly var s = ref segs[i];
                    minX = Math.Min(minX, s.CellX0 - x);
                    minZ = Math.Min(minZ, s.CellZ0 - z);
                    maxX = Math.Max(maxX, s.CellX1 - x);
                    maxZ = Math.Max(maxZ, s.CellZ1 - z);
                }
                x0 = (byte)Math.Clamp(minX, 0, Furthest);
                z0 = (byte)Math.Clamp(minZ, 0, Furthest);
                x1 = (byte)Math.Min(Math.Min(maxX, span - 1), Furthest);
                z1 = (byte)Math.Min(Math.Min(maxZ, span - 1), Furthest);
            }

            /// <summary>A window of cells as the runs of one bucket see it.</summary>
            public readonly struct Window
            {
                readonly int x0, z0, x1, z1;
                public Window(int cx0, int cx1, int cz0, int cz1, int x, int z)
                {
                    x0 = Math.Min(cx0 - x, Furthest);
                    z0 = Math.Min(cz0 - z, Furthest);
                    x1 = cx1 - x;
                    z1 = cz1 - z;
                }

                public bool Meets(in PieceRun run) => run.x0 <= x1 && run.x1 >= x0 && run.z0 <= z1 && run.z1 >= z0;
            }
        }
    }
}
