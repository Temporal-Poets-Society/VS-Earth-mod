using System;

namespace EarthMap.Core
{
    public enum GroundPart : byte { Top, Cover, DeepCover, Bed, Basement }

    /// <summary>Stores block intervals from the top, with the last layer running to the bottom of the world.</summary>
    public sealed class GroundColumn
    {
        /// <summary>Names used for GroundPart values in ore-layer rules.</summary>
        public static readonly string[] PartNames = { "top", "cover", "deep-cover", "bed", "basement" };

        /// <summary>The most layers and segments a column holds (ground rules 4; <see cref="FrozenMax"/> before).</summary>
        public const int Max = 128;
        /// <summary>Ground rules 1-3's cap (frozen): a layer past it extends the last one, whose material so runs down to the
        /// later layers' end (EA-0269).</summary>
        internal const int FrozenMax = 64;
        const int OverflowLastLayerOffset = 1;
        /// <summary>This column's cap: <see cref="Max"/> in rules 4 (<see cref="GroundColumnFacts.WideColumns"/>), else <see cref="FrozenMax"/>.</summary>
        internal int Cap = FrozenMax;
        /// <summary>Rules 4: layers this column merged at its cap (none known: real columns reach 35), each taking the slot of
        /// the last so the deepest material, the basement, stays last.</summary>
        internal int CapMerges;
        /// <summary>Rules 4: merges at the cap in this process (tests and tools read it).</summary>
        internal static long CapMergesInProcess;
        public int Count;
        public readonly int[] End = new int[Max], Material = new int[Max];
        /// <summary>Real depth (m) at the bottom of each layer. Not Curve.Metres(End): kept thin layers push the blocks below down.</summary>
        public readonly double[] EndMetres = new double[Max];
        /// <summary>Index into GroundSoils.Fertility for topsoil, or -1 when the column has none.</summary>
        public int TopsoilFertility = -1;
        /// <summary>Leaves rock below the cover unchanged when no template supplies bedrock.</summary>
        public bool HandOff;
        /// <summary>Ground rules 4 (<see cref="GroundColumnFacts.RockBelowHandOff"/>): at a hand-off, loose ground an earlier pass
        /// left right below the column's end becomes the rock beneath it.</summary>
        internal bool RockBelowHandOff;
        /// <summary>
        /// The layers as built, by part. Blocks are the same as <see cref="End"/>/<see cref="Material"/>, but a
        /// layer of the same material in another part, recipe or unit is a segment of its own. Segment i covers block depths
        /// from SegEnd[i-1] (0 for the first) to SegEnd[i]. SegSource: the top's kind (soil, peat, beach, riverbed, seabed),
        /// the cover recipe or deposit, the bed's template unit, or the basement's template.
        /// </summary>
        public int Segments;
        public readonly int[] SegEnd = new int[Max], SegMaterial = new int[Max];
        public readonly GroundPart[] SegPart = new GroundPart[Max];
        public readonly string[] SegSource = new string[Max];
        /// <summary>Ground rules 3: the event that left each segment (<see cref="GroundEventKind"/> + 1), 0 in rules 1 and 2.</summary>
        public readonly byte[] SegEvent = new byte[Max];
        /// <summary>The surface, cover recipe and bedrock template the column was built with.</summary>
        public GroundSurface Surface;
        public string Recipe, Template;
        /// <summary>What the layers being added belong to: their part, source and event (set by the step adding them).</summary>
        internal GroundPart part;
        internal string source;
        internal byte ev;
        /// <summary>Blocks the column covers from the top (int.MaxValue when it runs to the bottom of the world).</summary>
        public int Depth => Count > 0 ? End[Count - 1] : 0;

        /// <summary>The event byte of a segment (<see cref="SegEvent"/>) for an event.</summary>
        internal static byte EventByte(GroundEventKind kind) => (byte)((int)kind + 1);

        internal void Reset(GroundSurface surface, string recipe)
        {
            Count = 0; TopsoilFertility = -1; HandOff = false;
            Segments = 0; Surface = surface; Recipe = recipe; Template = null;
            CapMerges = 0;
        }

        public int MaterialAt(int depth)
        {
            for (int i = 0; i < Count; i++) if (depth < End[i]) return Material[i];
            return Count > 0 ? Material[Count - 1] : -1;
        }
        /// <summary>The segment holding block depth <paramref name="depth"/>; the last one below the column's end.</summary>
        public int SegmentAt(int depth)
        {
            for (int i = 0; i < Segments; i++) if (depth < SegEnd[i]) return i;
            return Segments - 1;
        }
        /// <summary>
        /// The next layer, down to block <paramref name="end"/> and <paramref name="endMetres"/>. One the curve gives no block
        /// gets one when <paramref name="keep"/> is set (the blocks below shift down until a thick layer takes up the shift),
        /// else it merges into the layer above.
        /// </summary>
        internal void Add(int material, int end, double endMetres, bool keep)
        {
            AddBlocks(material, end, endMetres, keep);
            // the segment: whatever blocks this layer added, in the part being built
            int bottom = Count > 0 ? End[Count - 1] : 0, prev = Segments > 0 ? SegEnd[Segments - 1] : 0;
            if (bottom <= prev) return;
            int m = Material[Count - 1];
            if (Segments > 0 && (Segments == Cap && Cap == FrozenMax || SegPart[Segments - 1] == part && SegMaterial[Segments - 1] == m && SegSource[Segments - 1] == source && SegEvent[Segments - 1] == ev))
            { SegEnd[Segments - 1] = bottom; return; }
            // rules 4 at the cap: the last segment takes the new one's place, as the layers do
            if (Segments == Cap) { Segments--; Merged(); }
            SegEnd[Segments] = bottom; SegMaterial[Segments] = m; SegPart[Segments] = part; SegSource[Segments] = source; SegEvent[Segments] = ev; Segments++;
        }

        void AddBlocks(int material, int end, double endMetres, bool keep)
        {
            int last = Count > 0 ? End[Count - 1] : 0;
            if (Count > 0 && Material[Count - 1] == material)
            {
                End[Count - 1] = Math.Max(last, end); EndMetres[Count - 1] = Math.Max(EndMetres[Count - 1], endMetres);
                return;
            }
            if (end <= last)
            {
                if (!keep) { if (Count > 0) EndMetres[Count - 1] = Math.Max(EndMetres[Count - 1], endMetres); return; }
                end = last + 1;
            }
            if (Count == Cap)
            {
                // rules 1-3 (frozen): the last layer runs on; rules 4: the new layer takes its slot, so the basement stays last
                if (Cap == FrozenMax) { End[Count - OverflowLastLayerOffset] = end; EndMetres[Count - OverflowLastLayerOffset] = endMetres; return; }
                Count--; Merged();
            }
            Material[Count] = material; End[Count] = end; EndMetres[Count] = endMetres; Count++;
        }

        /// <summary>Ground rules 4 (EA-0287): below a hand-off the ground data puts rock, so a run of loose ground another pass
        /// left from <paramref name="from"/> down (vanilla's soil on a thin inland column, its sand on a bare shore) is an
        /// error: it becomes the rock block right below it. A run ending on anything but rock the pass may rewrite (water,
        /// air, a structure, a kept block such as bauxite or kimberlite) stays. Loose: blocks <paramref name="ground"/> counts
        /// as natural ground, not <paramref name="rock"/>. Returns the blocks changed.</summary>
        internal static int RockOverLoose(int from, Func<int, int> blockAt, Action<int, int> setBlock, bool[] ground, bool[] rock)
        {
            int y = from, id = 0;
            for (; y >= 1; y--)
            {
                id = blockAt(y);
                if (id <= 0 || id >= ground.Length || !ground[id] || rock[id]) break;
            }
            if (y == from || y < 1 || id <= 0 || id >= ground.Length || !ground[id] || !rock[id]) return 0;
            for (int k = from; k > y; k--) setBlock(k, id);
            return from - y;
        }

        void Merged() { CapMerges++; System.Threading.Interlocked.Increment(ref CapMergesInProcess); }
    }
}
