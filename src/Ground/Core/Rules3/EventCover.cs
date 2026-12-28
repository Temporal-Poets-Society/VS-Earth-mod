using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    sealed class EventCover
    {
        const int DepositSaltStride = 16;
        struct Piece { public int Material; public double From, To; public GroundPart Part; public string Source; public byte Ev; public bool Horizon; }
        [ThreadStatic] static List<Piece> pieceBuffer;

        readonly GroundRules3 rules;
        readonly GroundMaterials materials;
        readonly GroundFrost frost;
        readonly Func<int, int> frozenOf;
        readonly DepthCurve curve;
        readonly LayerWriter writer;

        internal EventCover(GroundRules3 rules, GroundMaterials materials, GroundFrost frost, DepthCurve curve, LayerWriter writer)
        {
            this.rules = rules; this.materials = materials; this.frost = frost; this.frozenOf = frost.FrozenOf; this.curve = curve; this.writer = writer;
        }

        internal void Lay(GroundColumn col, in GroundSample s, double q, double top, long seed, bool layerRounding, bool peatSurface)
        {
            var pieces = pieceBuffer ??= new List<Piece>(64);
            pieces.Clear();
            double start = 0;
            for (int k = s.Plan.Count - 1; k >= 0; k--)
            {
                var d = s.Plan.Deposit(k);
                // the oldest takes the rest; a younger one its own thickness or its share of the cover, never more than is left;
                // a soil horizon's own thickness counts from under the topsoil (top), which covers the cover's first metres
                double below = d.UnderSoil ? Math.Max(0, top - start) : 0;
                double metres = k == 0 ? q - start : Math.Min(d.Fixed ? s.Plan.ShareOf(k) + below : s.Plan.ShareOf(k) * q, q - start);
                materials.WalkCover(d.Layers, s.Lat, s.NoiseLon, start, metres, top, seed, DepositSaltStride * k, s.Frozen, frozenOf, frost.BelowMetres,
                    (pieces, d.Name, ev: GroundColumn.EventByte(d.Event), horizon: d.UnderSoil),
                    static (st, m, a, b, compacted) => st.pieces.Add(new Piece
                        { Material = m, From = a, To = b, Part = compacted ? GroundPart.DeepCover : GroundPart.Cover, Source = st.Name, Ev = st.ev, Horizon = st.horizon }));
                start += metres;
            }

            if (layerRounding)
                foreach (var p in pieces) { col.part = p.Part; col.source = p.Source; col.ev = p.Ev; writer.Put(col, p.Material, p.From, p.To); }
            else if (pieces.Count > 0)
            {
                int n = pieces.Count, topBlocks = col.Depth;
                Span<double> ideal = stackalloc double[n], keep = stackalloc double[n];
                Span<int> blocks = stackalloc int[n];
                for (int i = 0; i < n; i++) ideal[i] = curve.Blocks(pieces[i].To) - curve.Blocks(pieces[i].From);
                // A material kind at least its threshold thick keeps one block, assigned to its thickest layer. A soil horizon
                // (rules 5's clay subsoil, the only underSoil deposit) keeps its own block apart from its kind's other layers,
                // on its first piece (the one right under the topsoil, unfrozen where frost splits it), before the other kinds, so
                // neither a thicker clay deeper down nor the growth limit takes its block; rules 2-4 have no horizon, so their
                // rounding is as it was.
                for (int i = 0; i < n; i++)
                {
                    keep[i] = 0;
                    string kind = rules.KeepClass[pieces[i].Material];
                    if (kind == null) continue;
                    if (pieces[i].Horizon)
                    {
                        if (i > 0 && pieces[i - 1].Horizon) continue;
                        double horizonMetres = 0;
                        for (int j = i; j < n && pieces[j].Horizon; j++) horizonMetres += pieces[j].To - pieces[j].From;
                        // served before every other kept kind (Apportion serves the largest first), as the growth may not reach all
                        if (horizonMetres >= rules.KeepMetres[pieces[i].Material]) keep[i] = double.MaxValue;
                        continue;
                    }
                    double kindMetres = 0; int thickest = -1;
                    for (int j = 0; j < n; j++)
                    {
                        if (rules.KeepClass[pieces[j].Material] != kind || pieces[j].Horizon) continue;
                        double t = pieces[j].To - pieces[j].From;
                        kindMetres += t;
                        if (thickest < 0 || t > pieces[thickest].To - pieces[thickest].From) thickest = j;
                    }
                    if (thickest == i && kindMetres >= rules.KeepMetres[pieces[i].Material]) keep[i] = kindMetres;
                }
                // A bog's peat surface keeps one block before other kinds, however thin the cover is.
                int surface = peatSurface && topBlocks == 0 ? 0 : -1;
                int total = ThicknessBudget.ColumnBlocks(curve.Blocks(top), curve.Blocks(pieces[n - 1].To), topBlocks) - topBlocks;
                ThicknessBudget.Apportion(ideal, keep, total, rules.MaxGrowBlocks, blocks, surface);
                int at = topBlocks;
                for (int i = 0; i < n; i++)
                {
                    var p = pieces[i];
                    at += blocks[i];
                    col.part = p.Part; col.source = p.Source; col.ev = p.Ev;
                    // a layer without a block joins the one above it (its metres too)
                    col.Add(p.Material, at, p.To, blocks[i] > 0);
                }
            }
            col.part = GroundPart.Cover; col.source = s.Cover;
        }
    }
}
