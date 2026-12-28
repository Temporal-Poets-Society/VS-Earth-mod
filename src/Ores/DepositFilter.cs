using System;
using System.Collections.Generic;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Vanilla's surface deposits on Earth (PatchVanilla's GeologyDeposits): clay and peat kept as often as
    /// <see cref="SurfaceDeposits"/> says, salt by its evidence; inside ground columns their clay, peat, soil and gravel give
    /// way to the ground's layers, and Earth's layer deposits start only there (0060). Also vanilla's salt map beyond Earth.
    /// </summary>
    sealed class DepositFilter : GeologySession.IDeposits
    {
        const string PeatCode = "peat";
        const string ClayCode = "clay";
        const string RedClayCode = "redclay";
        const string SaltCode = "halite";
        const string GravelCode = "gravel";
        const string SoilCode = "soil";
        const string LargeBogIronCode = "bogironlarge";
        const string SmallBogIronCode = "bogironsmall";
        const string BelowSurfaceGenerator = "disc-followsurfacebelow";
        const string TuffDepositPath = "deposits/rock/tuff.json";
        const string TuffCode = "tuff";
        /// <summary>Hash salts of the clay and peat draws (frozen).</summary>
        const int ClaySalt = 7411, PeatSalt = 7643;
        readonly GeologySession s;
        public DepositFilter(GeologySession session) { s = session; }

        /// <summary>The deposit codes this filter decides about.</summary>
        public bool Decides(DepositVariant variant)
        {
            string code = variant.Code;
            return code is PeatCode or ClayCode or RedClayCode or SaltCode || s.Layers != null && code is GravelCode or SoilCode or LargeBogIronCode or SmallBogIronCode || EarthOreLayers.IsLayerDeposit(variant)
                || IsVanillaTuff(variant);
        }

        /// <summary>Game 1.23's tuff, a rock deposit into sedimentary rock (worldgen/deposits/rock/tuff.json); not in 1.22.</summary>
        internal static bool IsVanillaTuff(DepositVariant variant)
            => variant?.Code == TuffCode && variant.fromFile is string f && f.EndsWith(TuffDepositPath, StringComparison.Ordinal);

        /// <summary>Andalusite code of Earth's aluminosilicates (earth-aluminosilicates.json).</summary>
        internal const string AndalusiteCode = "earth-andalusite";

        /// <summary>False: the native attempt does not run (it was refused, or Earth ran the generator itself).</summary>
        public bool Allow(IServerChunk[] chunks, int chunkX, int chunkZ, BlockPos pos, DepositVariant variant, IBlockAccessor blockAccessor, ref Dictionary<BlockPos, DepositVariant> subDeposits)
        {
            string code = variant.Code;
            var sample = s.SampleAt(pos.X, pos.Z, out var geo);
            // ground columns lay clay and peat as mapped layers; vanilla's random patches would double them
            bool columns = s.GroundOwns(sample, geo.Lat, geo.Lon);
            if (columns && code is ClayCode or RedClayCode or PeatCode) return false;
            // 0060: Earth's layer deposits start only where ground columns own the column; bauxite rules 1 (EA-0225): the
            // aluminosilicates also in regional rock, where regional geology lays their schist, gneiss, quartzite, slate and
            // phyllite only in mapped metamorphic belts (not in columns that keep vanilla's strata)
            // deposit set 2 (decision 0115): bog iron in vanilla's peat, in a world without ore layers (only such a world keeps it
            // in its list without them, EarthOreLayers.PruneDeposits)
            // (EA-0205) game 1.23's tuff turns sedimentary rock into tuff anywhere; regional rock lays its own tuff where tuff lies
            if (IsVanillaTuff(variant)) return !sample.HasRegionalBedrock;
            // geology rules 5 (EA-0242): andalusite only in rock heated at low pressure, not in a sedimentary basin's slate
            if (code == AndalusiteCode && GeologyFacts.AndalusiteProfiles(s.Version) && !sample.Profile.Andalusite) return false;
            if (EarthOreLayers.IsLayerDeposit(variant))
                return columns && s.Layers != null || s.RockAluminosilicates && variant.fromFile == EarthOreLayers.AluminosilicateFile && sample.HasRegionalBedrock
                    || s.Layers == null && variant.Code == EarthOreLayers.BogIronCode;
            // 0060: the columns also lay soil and alluvial gravel; Geology Additions' rocky bog iron gives way to Earth's bog peat;
            // vanilla's surface salt is off (salt flats come with the playa)
            if (columns && s.Layers != null && (code is GravelCode or SoilCode or LargeBogIronCode or SmallBogIronCode || code == SaltCode && variant.Generator == BelowSurfaceGenerator)) return false;
            if (code is GravelCode or SoilCode or LargeBogIronCode or SmallBogIronCode) return true;
            if (code == SaltCode)
            {
                // the physical setting of the centre is enough; relief is not needed
                var c = ColumnStore.Near(s.Model, pos.X, pos.Z);
                var site = DepositSite.AtCentre(c);
                bool surfaceBed = variant.Generator == BelowSurfaceGenerator;
                // evidence matters only for exposed beds; buried attempts keep native behaviour either way
                bool evidence = surfaceBed && (sample.MappedSalt || s.Catalog.SaltOccurrence(geo.Lat, geo.Lon) != null);
                switch (SurfaceDeposits.SaltDecision(sample, site, evidence, surfaceBed))
                {
                    case SurfaceDeposits.SaltPermission.Deny: return false;
                    case SurfaceDeposits.SaltPermission.Native: return true;
                }
                // favoured: a mapped salt flat may be cold (Altiplano); skip only the native warm-desert climate gate
                if (variant.GeneratorInst == null) return true;
                pos.Y = c.Top;
                variant.GeneratorInst.GenDeposit(blockAccessor, chunks, chunkX, chunkZ, pos, ref subDeposits);
                return false;
            }
            var habitat = s.Rock.Site(pos.X, pos.Z, out var column);
            if (code is ClayCode or RedClayCode)
            {
                // a frequency multiplier: deterministic per centre, so every chunk sharing this deposit agrees
                double clay = SurfaceDeposits.ClayFactor(sample, habitat);
                return clay > 0 && StableHash.Unit(s.Seed, pos.X, 0, pos.Z, ClaySalt) < clay;
            }
            double peat = SurfaceDeposits.PeatFactor(sample, habitat);
            if (peat <= 0 || StableHash.Unit(s.Seed, pos.X, 0, pos.Z, PeatSalt) >= peat) return false;
            // the vanilla 18 °C maximum excludes real tropical peat. Earth has already checked wetness, temperature and relief;
            // the normal generator keeps its size, substrate and roughness checks
            if (variant.GeneratorInst == null) return false;
            pos.Y = column.Top;
            variant.GeneratorInst.GenDeposit(blockAccessor, chunks, chunkX, chunkZ, pos, ref subDeposits);
            return false;
        }

        /// <summary>Vanilla's salt map (native generation potentials, not geological evidence) is kept on Earth, unknown regions
        /// included, and zero in the gutter and beyond the poles.</summary>
        public void MaskSaltMap(IMapRegion region, int regionX, int regionZ)
        {
            if (region.OreMaps == null || !region.OreMaps.TryGetValue(SaltCode, out var map) || map?.Data == null || map.InnerSize <= 0) return;
            var geometry = s.Model.Geometry;
            int regionSize = s.Api.WorldManager.RegionSize;
            double step = (double)regionSize / map.InnerSize;
            for (int z = 0; z < map.Size; z++) for (int x = 0; x < map.Size; x++)
            {
                double wx = regionX * regionSize + (x - map.TopLeftPadding + .5) * step;
                double wz = regionZ * regionSize + (z - map.TopLeftPadding + .5) * step;
                var geo = geometry.ToGeo(wx, wz);
                int index = z * map.Size + x;
                map.Data[index] = SurfaceDeposits.SaltMapValue(map.Data[index], geo.InGutter || geo.BeyondPole);
            }
        }
    }
}
