using System;
using System.Threading;
using Vintagestory.API.MathTools;

namespace EarthMap
{
    /// <summary>
    /// What the prospecting pick reads for Earth's ore maps: per deposit code the expected ore in a column, from the bound
    /// variants' attempts and placement rules, rules v3's ore bodies and rules v4's catalogue, over Earth's own rock column
    /// (cached per thread). Part of an <see cref="OreSession"/>; each EarthOreGenerator answers the pick through it.
    /// </summary>
    sealed class OreProspecting
    {
        const int ChunkColumns = 1024;
        const double ChunkColumnsDouble = 1024.0;
        const int PartsPerThousand = 1000;
        const double CatalogueBaseFactor = .2;
        const int CatalogueBlocksPerFactor = 10;
        readonly OreSession session;
        internal OreProspecting(OreSession session) { this.session = session; }

        /// <summary>The ground of a place: its surface, the top of its rock floor, and vanilla's simulated column for where Earth keeps
        /// vanilla strata.</summary>
        readonly record struct Place(int X, int Z, int Top, int Floor, int[] VanillaColumn);

        Place PlaceAt(EarthOreGenerator asked, BlockPos pos, int[] vanillaColumn)
        {
            int top = asked.TopAt(pos);
            // nothing was placed in the rock floor (decision 0050)
            return new Place(pos.X, pos.Z, top, top <= 1 ? 0 : session.Passes.RockFloorTop(pos.X, pos.Z, null), vanillaColumn);
        }

        /// <summary>What the pick reads of one deposit code.</summary>
        internal void Reading(EarthOreGenerator asked, BlockPos pos, int[] vanillaColumn, out double ppt, out double totalFactor)
        {
            Place? place = null;
            Reading(asked, pos, vanillaColumn, ref place, out ppt, out totalFactor);
        }

        /// <summary>What it reads of several at one place, whose ground is looked up once; NaN for a code this session did not bind.</summary>
        internal void Readings(BlockPos pos, int[] vanillaColumn, string[] codes, double[] ppt, double[] totalFactor)
        {
            Place? place = null;
            for (int i = 0; i < codes.Length; i++)
                if (session.ByCode != null && session.ByCode.TryGetValue(codes[i], out var same) && same.Length > 0)
                    Reading(same[0].Generator, pos, vanillaColumn, ref place, out ppt[i], out totalFactor[i]);
                else ppt[i] = totalFactor[i] = double.NaN;
        }

        void Reading(EarthOreGenerator asked, BlockPos pos, int[] vanillaColumn, ref Place? place, out double ppt, out double totalFactor)
        {
            try
            {
                place ??= PlaceAt(asked, pos, vanillaColumn);
                Expected(asked, place.Value, out ppt, out totalFactor);
            }
            catch (Exception e)
            {
                ppt = 0; totalFactor = 0;
                // logged once per session (CR-O4)
                if (Interlocked.Increment(ref session.ReadingErrors) == 1) session.Log.Error("Earth ores prospecting reading failed for {0}; reporting nothing. {1}", asked.Binding.Variant.Code, e);
            }
        }

        /// <summary>
        /// Expectation for the whole deposit code (the pick asks one variant per code): sum over natively mapped bound variants.
        /// Hosts come from Earth's strata (vanilla's simulated column where Earth keeps vanilla strata); factors from Earth.
        /// Formerly unmapped variants (clay, quartz, surface starters…) stay unlisted, as in vanilla.
        /// </summary>
        void Expected(EarthOreGenerator asked, Place pos, out double ppt, out double totalFactor)
        {
            ppt = 0; totalFactor = 0;
            int top = pos.Top, floor = pos.Floor;
            if (top <= 1) return;
            var column = EarthColumn(pos.X, pos.Z, top, floor, pos.VanillaColumn);
            int cx = pos.X >> 5, cz = pos.Z >> 5;
            var ctx = session.Context(cx, cz);
            // vanilla multiplies every variant's attempts by the world's deposit rate (globalDepositSpawnRate)
            double rate = session.DepositRate;
            foreach (var b in session.SameCode(asked.Binding))
            {
                if (!b.NativelyMapped) continue;
                if (b.IsChild)
                {
                    var pb = b.Parent;
                    if (pb == null) continue;
                    // the child is placed only where its own depth rules allow, at the parent's depths (GenerateChild)
                    var child = b.Generator;
                    double parentShare = pb.Generator.PlacedShare(pos.X, pos.Z, column, top, ctx, d => child.ChildDepthFactor(ctx, d));
                    double parentPpt = session.AttemptFactor(pb, cx, cz) * rate * parentShare * pb.Generator.ExpectedPerChunk / (top * ChunkColumnsDouble) * PartsPerThousand;
                    double childFactor = session.AttemptFactor(b, cx, cz);
                    ppt += parentPpt * b.Variant.TriesPerChunk / ChunkColumns * childFactor * b.Generator.ChildBlocks(pb.Generator.MeanThickness);
                    totalFactor = Math.Max(totalFactor, Math.Min(1, childFactor) * Math.Min(1, parentPpt / PartsPerThousand));
                    continue;
                }
                double f = session.AttemptFactor(b, cx, cz) * rate;
                double share = b.Generator.PlacedShare(pos.X, pos.Z, column, top, ctx);
                totalFactor = Math.Max(totalFactor, Math.Min(1, f) * share);
                ppt += f * share * b.Generator.ExpectedPerChunk / (top * ChunkColumnsDouble) * PartsPerThousand;
            }
            // coal measures (rules v3) under this column
            string code = asked.Binding.Variant.Code;
            double seam = session.Bodies.SeamBlocks(code, pos.X, pos.Z, top, floor, out double basin,
                asked.Layers == null ? null : (b, d) => b.Generator.CanPlace(column, top, d, pos.X, pos.Z));
            if (seam > 0)
            {
                ppt += seam / top * PartsPerThousand;
                totalFactor = Math.Max(totalFactor, basin);
            }
            // 0065 section 6: the deposit catalogue's bodies and beds in this column, as they are placed
            var deposits = session.Deposits;
            if (deposits != null)
            {
                double blocks = deposits.ColumnBlocks(code, pos.X, pos.Z, top, floor, column);
                if (blocks > 0)
                {
                    ppt += blocks / top * PartsPerThousand;
                    totalFactor = Math.Max(totalFactor, Math.Min(1, CatalogueBaseFactor + blocks / CatalogueBlocksPerFactor));
                }
            }
        }

        sealed class ColumnCache { public long Owner; public int X, Z, Top, Floor; public int[] Rock = Array.Empty<int>(); }
        [ThreadStatic] static ColumnCache columnCache;
        /// <summary>Rock per y (index 1..top) of Earth's strata at a column; falls back to vanilla's simulated column where Earth
        /// keeps vanilla strata. Empty at and below the rock floor's top <paramref name="floor"/> (0: none), where no deposit was placed.</summary>
        internal int[] EarthColumn(int x, int z, int top, int floor, int[] vanillaColumn)
        {
            var c = columnCache ??= new ColumnCache();
            if (c.Owner == session.CacheId && c.X == x && c.Z == z && c.Top == top && c.Floor == floor) return c.Rock;
            c.Owner = 0;   // incomplete while filling
            if (c.Rock.Length < top + 1) c.Rock = new int[top + 1];
            var geo = session.Geology;
            for (int y = 0; y <= top; y++)
            {
                int r = 0;
                if (y <= floor) { c.Rock[y] = 0; continue; }
                if (geo != null && y > 0)
                {
                    try { r = geo.RegionalRock(x, z, top - y, top); }
                    catch (Exception e)
                    {
                        // the rest of this column reads vanilla's simulated rock; logged once per session (CR-O4)
                        geo = null; r = 0;
                        if (Interlocked.Increment(ref session.ColumnErrors) == 1) session.Log.Error("Earth ores: reading Earth's rock for prospecting failed; vanilla's simulated column is used there (further errors suppressed). {0}", e);
                    }
                }
                c.Rock[y] = r > 0 ? r : vanillaColumn != null && y < vanillaColumn.Length ? vanillaColumn[y] : 0;
            }
            c.Owner = session.CacheId; c.X = x; c.Z = z; c.Top = top; c.Floor = floor;
            return c.Rock;
        }
    }
}
