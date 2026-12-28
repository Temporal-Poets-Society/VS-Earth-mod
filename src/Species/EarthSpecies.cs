using System.Collections.Generic;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>Gathers what this world places its plants, trees and animals by, for <see cref="SpeciesAnswers"/>.</summary>
    static class EarthSpecies
    {
        /// <summary>Reads the list of species and the mods' lists (20 to 40 ms, once); null where the list or the ranges can't be read.</summary>
        public static SpeciesAnswers Read(ICoreServerAPI api, WorldGenerationContext world, RegionalTreeCatalog trees)
        {
            string Text(string name) => api.Assets.TryGet(new AssetLocation("earth:config/" + name))?.ToText();
            string list = api.Assets.TryGet(new AssetLocation(SpeciesList.Asset))?.ToText();
            if (list == null) return null;
            var p = world.Params;
            // (as AnimalLimits opens the game's animals' limits: only there do they live by the ranges)
            bool animals = p.VanillaFaunaRanges >= 1 && !AnimalLimits.FaunaOff(world) && world.Rules.FaunaRanges?.Uses1318 == true;
            var installed = new HashSet<string>(api.ModLoader.Mods.Select(m => m.Info.ModID));
            var placement = api.ModLoader.GetModSystem<EarthPlacement>()?.Catalogue;
            var plants = api.ModLoader.GetModSystem<EarthPlants>()?.Catalog;
            var packs = api.ModLoader.GetModSystem<EarthFaunaSystem>()?.Catalog;
            // (a world that places nothing by the ranges doesn't hold their 12 MB)
            bool used = placement != null || plants != null || trees != null || animals || packs != null;
            var ranges = used ? RangeFile.Load(api) : null;
            if (used && ranges == null) return null;
            return new SpeciesAnswers(new SpeciesList(list), new SpeciesWorld(world.Model, ranges,
                placement, plants, trees, animals ? world.Rules.FaunaRanges : null, packs,
                r => !RegionalFaunaCatalog.Blocked(r, p.IncludeExtinctAnimals),
                SpeciesOwners.Read(Text("placement.json"), Text("regionalplants.json"), Text("regionaltrees.json"), Text("fauna-vanilla.json"), Text("fauna-species.json")),
                installed.Contains));
        }
    }
}
