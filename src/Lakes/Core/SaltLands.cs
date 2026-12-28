using System;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0449, decision 0157) Where salt pans and salt lakes lie: data/salt-lands-1.bin (tools/bake_salt_lands.py), GLWD v2's saline lakes, salt pans and brackish wetlands (Lehner et al. 2025, CC BY 4.0).
    /// The lake outlines call salt only the flat water of real deserts (under 250 mm of rain a year), not the salt lakes of the steppes, of Australia's wheat belt or of Tibet.
    /// A bit for each cell of 0.1° that has a km² or more of them in it or in one of the eight round it. Immutable, thread-safe.
    /// </summary>
    public sealed class SaltLands
    {
        public const string FileName = "salt-lands-1.bin";
        const string Magic = "EMSL";
        const int FileVersion = 1, HeaderBytes = 24;

        readonly int perDegree, cols, rows, north;
        readonly byte[] bits;

        SaltLands(int perDegree, int cols, int rows, int north, byte[] bits)
        {
            this.perDegree = perDegree; this.cols = cols; this.rows = rows; this.north = north; this.bits = bits;
        }

        /// <summary>The embedded grid.</summary>
        public static SaltLands Load()
        {
            using var s = typeof(SaltLands).Assembly.GetManifestResourceStream("EarthMap." + FileName) ?? throw new FileNotFoundException(FileName + " is not in this build");
            return Read(EarthBinary.ReadAll(s));
        }

        public static SaltLands Read(byte[] file)
        {
            EarthBinary.Expect(file, Magic, HeaderBytes, FileName);
            int N(int i) => BitConverter.ToInt32(file, 4 * i);
            int perDegree = N(2), cols = N(3), rows = N(4);
            if (N(1) != FileVersion || perDegree <= 0 || cols != 360 * perDegree || rows <= 0 || rows > 180 * perDegree) throw new InvalidDataException(FileName + ": layout mismatch");
            byte[] bits = EarthBinary.UnbrotliAll(file, HeaderBytes, FileName);
            if (bits.Length != (rows * cols + 7) / 8) throw new InvalidDataException(FileName + ": " + bits.Length + " bytes for " + rows + " rows of " + cols);
            return new SaltLands(perDegree, cols, rows, N(5), bits);
        }

        bool Cell(int row, int col)
        {
            if (row < 0 || row >= rows) return false;
            int i = row * cols + (col % cols + cols) % cols;
            return (bits[i >> 3] >> (7 - (i & 7)) & 1) != 0;
        }

        /// <summary>0..1: how much of the land here is salt land, bilinear between the cells' middles, so that it ends over some 11 km and not at a line.</summary>
        public double Share(double lat, double lon)
        {
            double fy = (north - lat) * perDegree - .5, fx = (lon + 180) * perDegree - .5;
            int r = (int)Math.Floor(fy), c = (int)Math.Floor(fx);
            double ty = fy - r, tx = fx - c;
            return (Cell(r, c) ? (1 - ty) * (1 - tx) : 0) + (Cell(r, c + 1) ? (1 - ty) * tx : 0) + (Cell(r + 1, c) ? ty * (1 - tx) : 0) + (Cell(r + 1, c + 1) ? ty * tx : 0);
        }
    }
}
