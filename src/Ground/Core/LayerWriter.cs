using System;

namespace EarthMap.Core
{
    // Thin layers at least minLayerMetres thick keep one block; thinner layers merge upward.
    sealed class LayerWriter
    {
        readonly DepthCurve curve;
        readonly double minLayerMetres;
        readonly GroundMaterials materials;

        internal LayerWriter(DepthCurve curve, double minLayerMetres, GroundMaterials materials)
        {
            this.curve = curve; this.minLayerMetres = minLayerMetres; this.materials = materials;
        }

        /// <summary>The block a depth of <paramref name="metres"/> ends at, rounded half away from zero.</summary>
        public int Blocks(double metres) => (int)Math.Round(curve.Blocks(metres), MidpointRounding.AwayFromZero);

        public void Put(GroundColumn col, int material, double from, double to) => col.Add(material, Blocks(to), to, to - from >= minLayerMetres);

        internal void PutCompacted(GroundColumn col, int material, double from, double to, bool compacted)
        {
            if (!compacted) { Put(col, material, from, to); return; }
            var part = col.part;
            if (part == GroundPart.Cover) col.part = GroundPart.DeepCover; // cover turned to rock; compacted beds stay beds
            Put(col, material, from, to);
            col.part = part;
        }

        public void AddLayer(GroundColumn col, int material, double from, double to)
            => materials.CompactSplit(material, from, to, (writer: this, col),
                static (s, m, a, b, compacted) => s.writer.PutCompacted(s.col, m, a, b, compacted));
    }
}
