using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// The 0.5° GLiM and GUM grid (geology-grids-v1.json; classes in <see cref="GlimClass"/> and <see cref="GumClass"/>),
    /// shared by every geology rules version and never baked again (rules 1 worlds fingerprint its bytes). Rules 2 and later
    /// fill its gaps at load: the coast's no-data cells from the nearest mapped cell (<see cref="FillGaps"/>), and in rules 3
    /// and 4 GLiM's unconsolidated cover from the nearest bedrock (<see cref="FillCover"/>).
    /// </summary>
    public sealed class GeologyGrid
    {
        public const int Width = 720, Height = 360, Cells = Width * Height;

        /// <summary>The file as stored.</summary>
        public sealed class GridFile
        {
            public int Version { get; set; }
            public int Width { get; set; }
            public int Height { get; set; }
            public double CellSize { get; set; }
            public double West { get; set; }
            public double North { get; set; }
            public byte[] Lithology { get; set; }
            public byte[] Sediment { get; set; }
        }

        /// <summary>The file's own classes (the fingerprint and rules 1 read these).</summary>
        public byte[] SourceLithology { get; }
        public byte[] SourceSediment { get; }
        /// <summary>The classes generation reads: the source's, with this version's fills.</summary>
        public byte[] Lithology { get; private set; }
        public byte[] Sediment { get; private set; }
        /// <summary>Cells whose lithology was borrowed by a fill (null without fills).</summary>
        public bool[] Filled { get; private set; }

        public GeologyGrid(GridFile file)
        {
            if (file == null || file.Version != 1 || file.Width != Width || file.Height != Height || file.CellSize != .5 || file.West != -180 || file.North != 90
                || file.Lithology?.Length != Cells || file.Sediment?.Length != Cells)
                throw new ArgumentException("Unsupported or incomplete regional geology dataset");
            SourceLithology = Lithology = file.Lithology;
            SourceSediment = Sediment = file.Sediment;
        }

        /// <summary>
        /// Rules 2: each cell of a no-data class (<paramref name="gapClasses"/>: the sea, water, no data, ice) takes the
        /// lithology of the nearest cell of another class within <paramref name="radius"/> cells, and its sediment class too
        /// where it has none. Reads the source classes.
        /// </summary>
        public void FillGaps(double radius, int[] gapClasses)
        {
            var lith = SourceLithology; var sed = SourceSediment;
            var l = (byte[])lith.Clone(); var s = (byte[])sed.Clone(); var f = new bool[l.Length];
            var gap = new bool[256];
            foreach (int c in gapClasses) if (c >= 0 && c < 256) gap[c] = true;
            NearestFill(lith, radius, c => gap[c], c => !gap[c], (i, j) =>
            {
                l[i] = lith[j]; f[i] = true;
                if (sed[i] == 0) s[i] = sed[j];
            });
            Lithology = l; Sediment = s; Filled = f;
        }

        /// <summary>
        /// Rules 3 (decision 0101): cells of unconsolidated cover (GLiM su) take the lithology of the nearest bedrock cell
        /// (<see cref="GlimClass.Bedrock"/>) within <paramref name="radius"/> cells, after <see cref="FillGaps"/>; their sediment
        /// class stays their own.
        /// </summary>
        public void FillCover(double radius)
        {
            if (Filled == null) throw new InvalidOperationException("the cover fill follows the gap fill");
            var lith = Lithology; var filled = Filled;
            var src = (byte[])lith.Clone();
            NearestFill(src, radius, c => c == GlimClass.Su, GlimClass.Bedrock, (i, j) => { lith[i] = src[j]; filled[i] = true; });
        }

        /// <summary>Each cell <paramref name="empty"/> takes, through <paramref name="take"/>, the first <paramref name="donor"/>
        /// cell of <paramref name="from"/> within <paramref name="radius"/> cells: nearest first, then north to south, then west
        /// to east; across the date line, never across a pole.</summary>
        static void NearestFill(byte[] from, double radius, Func<byte, bool> empty, Func<byte, bool> donor, Action<int, int> take)
        {
            int r = (int)Math.Floor(radius);
            var offsets = new List<(int dx, int dz, double d)>();
            for (int dz = -r; dz <= r; dz++) for (int dx = -r; dx <= r; dx++) { double d = Math.Sqrt(dx * dx + dz * dz); if (d > 0 && d <= radius + 1e-9) offsets.Add((dx, dz, d)); }
            offsets.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.dz != b.dz ? a.dz.CompareTo(b.dz) : a.dx.CompareTo(b.dx));
            for (int z = 0; z < Height; z++) for (int x = 0; x < Width; x++)
            {
                int i = z * Width + x;
                if (!empty(from[i])) continue;
                foreach (var o in offsets)
                {
                    int zz = z + o.dz; if (zz < 0 || zz >= Height) continue;
                    int j = zz * Width + ((x + o.dx) % Width + Width) % Width;
                    if (!donor(from[j])) continue;
                    take(i, j);
                    break;
                }
            }
        }
    }
}
