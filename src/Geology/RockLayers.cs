using System;
using System.Collections.Generic;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Geology rules 5 (EA-0190, decision 0120): sand and gravel on Earth's own rocks. Vanilla's block layers (sand, gravel,
    /// beach, lake and ocean beds) find their block for a column through the top rock, in tables built only for vanilla's
    /// strata rocks (BlockLayer.Init over rockstrata.json); on gneiss, schist, dolostone, gypsum, tuff, marble or Geology
    /// Additions' rocks they laid nothing. Here every table also gets each such rock the rules name a stand-in for
    /// (<see cref="GeologyMaterial.Layers"/>): its own layer block where the game has one, else the stand-in's. Vanilla's
    /// shared instance (BlockLayerConfig.GetInstance) is extended at WorldReady and again after GenBlockLayers.InitWorldGen,
    /// which drops and rebuilds it when world generation starts and on /wgen regen; entries vanilla made are never changed,
    /// so running again adds nothing. Earth's own sand and gravel cover takes
    /// the same stand-ins (<see cref="RockBlocks"/>).
    /// </summary>
    static class RockLayers
    {
        /// <summary>The pairs (a rock's block, its stand-in's block) of the world's rules: materials with a stand-in whose block
        /// is not the stand-in's.</summary>
        internal static List<(int Rock, int StandIn)> Pairs(RegionalGeologyCatalog catalog, int[] materialBlocks)
        {
            var pairs = new List<(int, int)>();
            if (!GeologyFacts.RockLayers(catalog.Version)) return pairs;
            var materials = catalog.Materials;
            for (int i = 0; i < materials.Count; i++)
            {
                if (materials[i].Layers == null) continue;
                int rock = materialBlocks[i], stand = materialBlocks[catalog.MaterialIndex(materials[i].Layers)];
                if (rock > 0 && stand > 0 && rock != stand && !pairs.Exists(p => p.Item1 == rock)) pairs.Add((rock, stand));
            }
            return pairs;
        }

        /// <summary>Every rock-keyed table of vanilla's block layers (its template code with "{rocktype}" and its map from a rock
        /// block to the layer block): the layers' own, their by-climate and by-biome entries, the lake and ocean beds, the beach.</summary>
        static void Tables(BlockLayerConfig config, Action<AssetLocation, Dictionary<int, int>> table)
        {
            void Table(AssetLocation template, Dictionary<int, int> map)
            {
                if (template != null && map != null && template.Path.Contains("{rocktype}")) table(template, map);
            }
            void Layer(BlockLayer layer)
            {
                if (layer == null) return;
                Table(layer.BlockCode, layer.BlockIdMapping);
                foreach (var m in layer.BlockCodeByMin ?? Array.Empty<BlockLayerCodeByMin>()) if (m != null) Table(m.BlockCode, m.BlockIdMapping);
                foreach (var b in layer.BlockCodeByBiome ?? Array.Empty<BlockLayerCodeByBiome>()) if (b != null) Table(b.BlockCode, b.BlockIdMapping);
            }
            foreach (var layer in config.Blocklayers ?? Array.Empty<BlockLayer>()) Layer(layer);
            foreach (var bed in config.LakeBedLayer?.BlockCodeByMin ?? Array.Empty<LakeBedBlockCodeByMin>()) if (bed != null) Table(bed.BlockCode, bed.BlockIdMapping);
            foreach (var bed in config.OceanBedLayer?.BlockCodeByMin ?? Array.Empty<LakeBedBlockCodeByMin>()) if (bed != null) Table(bed.BlockCode, bed.BlockIdMapping);
            if (config.BeachLayer != null) Table(config.BeachLayer.BlockCode, config.BeachLayer.BlockIdMapping);
        }

        /// <summary>The self-test's check: the rock-keyed tables, and how many lack a pair's rock where they map its stand-in.</summary>
        internal static (int Tables, int Missing) Check(ICoreServerAPI api, List<(int Rock, int StandIn)> pairs)
        {
            int tables = 0, missing = 0;
            Tables(BlockLayerConfig.GetInstance(api), (_, map) =>
            {
                tables++;
                foreach (var (rock, stand) in pairs) if (map.ContainsKey(stand) && !map.ContainsKey(rock)) missing++;
            });
            return (tables, missing);
        }

        /// <summary>Adds the pairs' rocks to every rock-keyed table of vanilla's block layers; the number of entries added.</summary>
        internal static int Apply(ICoreServerAPI api, List<(int Rock, int StandIn)> pairs)
        {
            if (pairs.Count == 0) return 0;
            int added = 0;
            Tables(BlockLayerConfig.GetInstance(api), (template, map) =>
            {
                foreach (var (rock, stand) in pairs)
                {
                    if (map.ContainsKey(rock)) continue;
                    string name = api.World.GetBlock(rock)?.Code?.Path;
                    int own = name != null && name.StartsWith("rock-", StringComparison.Ordinal)
                        ? api.World.GetBlock(template.CopyWithPath(template.Path.Replace("{rocktype}", name.Substring(5))))?.BlockId ?? 0 : 0;
                    int id = own > 0 ? own : map.TryGetValue(stand, out int s) ? s : 0;
                    if (id <= 0) continue;
                    map[rock] = id;
                    added++;
                }
            });
            return added;
        }
    }
}
