using System;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0418) The game's loose stones and boulders look for ground up to three blocks under the spot picked for them, with no
    /// stop at the world's floor. A spot in the lowest two layers put one at y -1 or -2, and the column's rain height became
    /// 65535 or 65534: no rain or snow reached the ground there.
    /// </summary>
    public static class LooseRocks
    {
        /// <summary>How far down (blocks) a loose rock may look for ground from y, never past the lowest block.</summary>
        public static int Depth(int y, int depth) => Math.Min(depth, Math.Max(0, y));
    }
}
