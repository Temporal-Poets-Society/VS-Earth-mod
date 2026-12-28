namespace EarthMap.Core
{
    /// <summary>
    /// A set of regions of one <see cref="BotanicalRegions"/> index, as bits: every range file's region list (plant and
    /// placement taxa, trees and their analogues, fauna, vanilla animals, people) is one of these
    /// (<see cref="BotanicalRegions.Set"/>). Filled while its catalogue is built, read-only after; a region outside the index
    /// (-1: none) is never in it.
    /// </summary>
    public sealed class RegionSet
    {
        readonly ulong[] bits;

        internal RegionSet(int count) { bits = new ulong[(count + 63) >> 6]; }

        internal void Add(int region) => bits[region >> 6] |= 1UL << (region & 63);


        public bool Contains(int region) => (uint)region < (uint)(bits.Length << 6) && (bits[region >> 6] & (1UL << (region & 63))) != 0;

        public bool this[int region] => Contains(region);
    }
}
