using System;
using System.Collections.Generic;
using EarthMap.Core;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>
    /// The real ores of one world, made from the shipped files (<see cref="RealOreFiles.Shipped"/>) and the settings it saved. Nothing here needs a
    /// running server, so that a test can make one.
    /// </summary>
    sealed class RealOreWorld
    {
        /// <summary>The seed of the ores, apart from the other users of the world's seed.</summary>
        const long Salt = 0x5245414C4F524553;

        public RealOrePlan Plan { get; }
        public RealOreBlocks Blocks { get; }
        public RealOreGround Ground { get; }
        public RealOrePlacer Placer { get; }

        /// <param name="settings">EarthParams.RealOreSettings, as the world saved them.</param>
        /// <param name="store">The folder of Earth's data store.</param>
        /// <param name="config">A file of the mod's config folder, by name.</param>
        /// <param name="regionalRock">EarthGeology.RegionalRock: x, z, depth below the top, the top.</param>
        /// <param name="floorTop">IPassState.RockFloorTop: the highest block of the rock floor in a column.</param>
        public RealOreWorld(string settings, long noiseSeed, TerrainModel model, RealOreKind[] kinds, IReadOnlyDictionary<string, VanillaSpot> vanilla, string store, System.Func<string, IAsset> config,
            IWorldAccessor world, System.Func<double, double, int, int, int> regionalRock, System.Func<int, int, IMapChunk, int> floorTop)
        {
            var files = RealOreFiles.Shipped;
            Plan = new RealOrePlan(kinds, RealOreSettings.Read(settings), vanilla, RealOreLevels.Load(store),
                new RealOreDirections(config(files.Directions).Data), new RealOrePlaces(config(files.Places).ToText()), model.Geometry, noiseSeed ^ Salt);
            Blocks = new RealOreBlocks(world, Plan.Kinds);
            Ground = new RealOreGround(model, regionalRock, Blocks);
            Placer = new RealOrePlacer(Plan, Blocks, Ground, floorTop);
        }
    }
}
