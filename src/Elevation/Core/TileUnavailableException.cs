using System;

namespace EarthMap.Core
{
    /// <summary>
    /// A GLO-90 square a chunk needs could not be fetched while the game runs (the network,
    /// the release down, no room on the disk). The chunk is not made now: Earth's terrain pass notes it, it is saved empty
    /// and made again at the next start, instead of taking the built-in heights there for good.
    /// </summary>
    public sealed class TileUnavailableException : Exception
    {
        public readonly int LatS, LonW;
        public TileUnavailableException(int latS, int lonW, string message) : base(message) { LatS = latS; LonW = lonW; }
    }
}
