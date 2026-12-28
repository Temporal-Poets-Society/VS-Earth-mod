using System;

namespace EarthMap.Core
{
    /// <summary>
    /// The world is a ring, and the land just past the jump line is the land of its other end. So it holds the same ore: all rules count
    /// within the ring, and what they find is moved to where it was asked.
    /// </summary>
    internal readonly struct JumpLine
    {
        /// <summary>The ring closes when it is whole corners of the ore maps long, as every ring of Cylinder World is.</summary>
        const int Corner = 256;
        readonly int start, length;
        /// <summary>How many blocks along x the same land lies again: here, and one ring on to each side.</summary>
        public int[] Laps { get; }

        public JumpLine(EarthGeometry geometry)
        {
            bool closes = geometry.Wraps && geometry.RingLength > 0 && geometry.RingLength % Corner == 0 && geometry.RingStart % Corner == 0;
            start = closes ? (int)geometry.RingStart : 0; length = closes ? (int)geometry.RingLength : 0;
            Laps = closes ? new[] { 0, length, -length } : new[] { 0 };
        }

        /// <summary>Does this stretch of x touch the ring?</summary>
        public bool Touches(double from, double to) => to >= start && from <= start + length;

        /// <summary>The blocks to add to x to come to the same land within the ring: none, or whole rings.</summary>
        public int ToRing(double x) => length == 0 ? 0 : -(int)Math.Floor((x - start) / length) * length;
    }
}
