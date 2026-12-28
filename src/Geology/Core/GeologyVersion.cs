using System;

namespace EarthMap.Core
{
    /// <summary>
    /// The one place a geology rules number becomes behaviour (decision 0109). Each mechanic that differs between versions is
    /// a type (cells, contact warp, bed layout, cover, relief footprint), picked here once per catalogue or world from
    /// <see cref="GeologyFacts"/>; no other rock code asks for the number (GeologyRules checks that each version's file has
    /// its sections). Every version stays reproducible block for block (golden-rock.json).
    /// </summary>
    public static class GeologyVersion
    {
        // Thirty arcseconds is one sixtieth of the coarse half-degree cell.
        const int FineCellsPerCoarseCell = 60;
        /// <summary>The grid's fills at load: the gaps (rules 2 and later), and from rules 3 GLiM's unconsolidated cover.</summary>
        public static void Fill(GeologyRules rules, GeologyGrid grid)
        {
            var g = rules.Generation;
            grid.FillGaps(g.FillRadiusCells.Value, g.FillLithology);
            if (GeologyFacts.CoveredFill(rules.Version) && g.CoveredFillRadiusCells > 0) grid.FillCover(g.CoveredFillRadiusCells.Value);
        }

        /// <summary>Rules 4 (EA-0198): the world reads the 30″ rock set, fetched before its first chunk (GeologyDownloads).</summary>
        public static bool ReadsRockSet(int version) => GeologyFacts.FineRock(version);

        /// <summary>Rules 7 (EA-0407): the world also reads the plausible rock of unmapped land.</summary>
        public static bool ReadsUnmappedRock(int version) => GeologyFacts.RockWhereUnmapped(version);

        /// <summary>The nearest jittered seed's cell (rules 2 and later).</summary>
        public static GeologyCells Cells(GeologyRules rules) => new JitteredCells(rules.Generation.VoronoiJitter.Value);

        /// <summary>
        /// The contact warp at the saved half-width <paramref name="width"/>: rules 2's, with the low octave at the 0.5° cell's
        /// scale (<paramref name="cellBlocks"/>). Rules 4 with its rock set (EA-0198) bends at the 30″ cell's
        /// scale, 1/60 of the 0.5° cell, and at most one such cell wide, so contacts keep the finer map's detail at every
        /// scale. <paramref name="contactWidth"/>: the half-width generation uses.
        /// </summary>
        public static ContactWarp Warp(RegionalGeologyCatalog catalog, long seed, double width, double cellBlocks, out double contactWidth)
        {
            if (GeologyFacts.FineRock(catalog.Version) && catalog.Rocks != null)
            {
                width = Math.Min(width, cellBlocks / FineCellsPerCoarseCell);
                cellBlocks /= FineCellsPerCoarseCell;
            }
            contactWidth = width;
            var g = catalog.Generation;
            return new WarpRulesTwo(seed, width, cellBlocks, g.WarpLowWavelengthCells.Value, g.WarpLowAmplitudeCells.Value);
        }

        /// <summary>Beds hanging below the reference surface (rules 2 and later).</summary>
        public static BedLayout Beds(RegionalGeologyCatalog catalog, IFinalColumns model, long seed, double cellBlocks)
        {
            var g = catalog.Generation;
            return new ReferenceBeds(new GeologyReference(model, seed, cellBlocks, g.DatumRadiusCells.Value, g.StrataThicknessPerSeaLevel.Value, g.DatumUndulation.Value, g.ThicknessVariation.Value));
        }

        /// <summary>The sand and gravel cover, its gravel in lenses (rules 2 and later).</summary>
        public static SurfaceCover Cover(RegionalGeologyCatalog catalog, long seed) => new(new GravelLenses(catalog.Generation, seed));

        /// <summary>The clay and peat setting's neighbours: 12 blocks (rules 2), 1.2 km (rules 3 and later).</summary>
        public static int FootprintBlocks(int version, EarthGeometry geometry)
            => GeologyFacts.ReliefInMetres(version) ? DepositSite.FootprintBlocks(geometry.BlocksPerDegreeZ) : DepositSite.RulesTwoFootprintBlocks;
    }

    /// <summary>
    /// A world's rock (decision 0109): its catalogue with the version's mechanics bound to the world's layout and seed. Built
    /// once per world (EarthGeology), per layout in the tests. Immutable and thread-safe.
    /// </summary>
    public sealed class RockWorld
    {
        public RegionalGeologyCatalog Catalog { get; }
        public IFinalColumns Model { get; }
        public long Seed { get; }
        /// <summary>Blocks per 0.5° cell (north-south).</summary>
        public double CellBlocks { get; }
        /// <summary>The saved contact half-width (EarthParams.GeologyTransitionBlocks), and the one generation uses.</summary>
        public double SavedWidth { get; }
        public double ContactWidth { get; }
        public ContactWarp Warp { get; }
        public BedLayout Beds { get; }
        public SurfaceCover Cover { get; }
        /// <summary>The clay and peat setting's neighbour distance (blocks).</summary>
        public int FootprintBlocks { get; }
        /// <summary>The reference surface the beds hang below (rules 2 and later), else null.</summary>
        public GeologyReference Reference => (Beds as ReferenceBeds)?.Reference;

        public RockWorld(RegionalGeologyCatalog catalog, IFinalColumns model, long seed, double width)
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Seed = seed;
            SavedWidth = width;
            CellBlocks = model.Geometry.BlocksPerDegreeZ * .5;
            Warp = GeologyVersion.Warp(catalog, seed, width, CellBlocks, out double contact);
            ContactWidth = contact;
            Beds = GeologyVersion.Beds(catalog, model, seed, CellBlocks);
            Cover = GeologyVersion.Cover(catalog, seed);
            FootprintBlocks = GeologyVersion.FootprintBlocks(catalog.Version, model.Geometry);
        }

        /// <summary>
        /// The rules' answer for a world column, displaced by the contact warp first; <paramref name="original"/> is the
        /// column's own position. Gutter and beyond-pole columns never borrow real Earth, and a warp into them falls back to
        /// the column's own position.
        /// </summary>
        public GeologySample Sample(double x, double z, out EarthGeometry.GeoPos original)
        {
            var geometry = Model.Geometry;
            original = geometry.ToGeo(x, z);
            if (original.InGutter || original.BeyondPole) return Catalog.At(original.Lat, original.Lon, true);
            var w = Warp.At(x, z);
            var blended = geometry.ToGeo(w.X, w.Z);
            return blended.InGutter || blended.BeyondPole ? Catalog.At(original.Lat, original.Lon) : Catalog.At(blended.Lat, blended.Lon);
        }

        /// <summary>The warped position a column's rock comes from (for the report).</summary>
        public EarthGeometry.GeoPos Blended(double x, double z) { var w = Warp.At(x, z); return Model.Geometry.ToGeo(w.X, w.Z); }

        /// <summary>The clay and peat setting of a deposit centre.</summary>
        public DepositSite Site(double x, double z, out TerrainModel.Column center) => DepositSite.At(Model, x, z, out center, FootprintBlocks);
    }
}
