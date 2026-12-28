using System;

namespace EarthMap.Core
{
    /// <summary>
    /// A square of the open land's samples: each one's level and water. A tile of the open land reads a border of 3 km round
    /// itself, several times its own samples, and its neighbours read the same border again; from kept squares each sample's
    /// column is asked for once. A sample is a function of its place alone, so a square let go comes back the same;
    /// one made while a height was missing is not kept (<see cref="OnFinalHeights"/>).
    /// </summary>
    sealed class LandSamples
    {
        /// <summary>Samples along a square's side.</summary>
        public const int Side = 64;

        /// <summary>A sample's water. Several may hold.</summary>
        [Flags]
        public enum Water : byte { None = 0, River = 1, Still = 2, Inland = 4 }

        readonly double[] level = new double[Side * Side];
        readonly Water[] water = new Water[Side * Side];

        /// <summary>Every height read was the one chunk generation reads, so the square may be kept. False: one took the built-in
        /// height for a GLO-90 tile that could not be fetched now, and it is right once the tile is here.</summary>
        public bool OnFinalHeights { get; set; }

        /// <param name="squareX">the square, counted from the world's corner.</param>
        /// <param name="spacing">blocks between samples, each read at the middle.</param>
        /// <param name="sampleAt">the level and water at a block place.</param>
        public LandSamples(int squareX, int squareZ, int spacing, Func<double, double, (double Level, Water Water)> sampleAt)
        {
            double x0 = (double)squareX * Side * spacing, z0 = (double)squareZ * Side * spacing;
            for (int j = 0; j < Side; j++)
                for (int i = 0; i < Side; i++)
                    (level[j * Side + i], water[j * Side + i]) = sampleAt(Math.Floor(x0 + (i + 0.5) * spacing), Math.Floor(z0 + (j + 0.5) * spacing));
        }

        /// <summary>The samples of the window of <paramref name="width"/> x <paramref name="height"/> whose north-west sample is
        /// (<paramref name="i0"/>, <paramref name="j0"/>), counted from the world's corner; row by row.</summary>
        public static void Read(Func<int, int, LandSamples> square, int i0, int j0, int width, int height, double[] level, Water[] water)
        {
            for (int j = 0; j < height;)
            {
                int squareZ = (int)Math.Floor((double)(j0 + j) / Side), fromZ = j0 + j - squareZ * Side, rows = Math.Min(Side - fromZ, height - j);
                for (int i = 0; i < width;)
                {
                    int squareX = (int)Math.Floor((double)(i0 + i) / Side), fromX = i0 + i - squareX * Side, n = Math.Min(Side - fromX, width - i);
                    var s = square(squareX, squareZ);
                    for (int r = 0; r < rows; r++)
                    {
                        Array.Copy(s.level, (fromZ + r) * Side + fromX, level, (j + r) * width + i, n);
                        Array.Copy(s.water, (fromZ + r) * Side + fromX, water, (j + r) * width + i, n);
                    }
                    i += n;
                }
                j += rows;
            }
        }
    }
}
