using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// The blocks of a world's rock: each rules material's block (<see cref="Resolve"/>), and what the passes ask of every
    /// block (rock to replace, top rock, soil cover, clay or peat, gravel; a rock's own sand and gravel). Fixed after setup.
    /// </summary>
    sealed class RockBlocks
    {
        internal const string RockPrefix = "rock-", SoilPrefix = "soil-", SandPrefix = "sand-", GravelPrefix = "gravel-", RawClayPrefix = "rawclay-", PeatPrefix = "peat-";
        const int RockPrefixLength = 5;
        /// <summary>Block of each rules material (index into the catalogue's materials).</summary>
        public int[] Material { get; private set; }
        /// <summary>(Decision 0083) The rocks this world was generated with whose block is gone this session (a provider removed).</summary>
        public IReadOnlyList<string> Lost => lost;
        /// <summary>Materials laid as their vanilla stand-in (id→block), for the log and the report.</summary>
        public string Proxies { get; private set; }
        readonly List<string> lost = new();

        // per block id; immutable after BuildTables, shared by the world-generation threads
        public bool[] ReplaceRock { get; private set; }
        public bool[] IsRock { get; private set; }
        public bool[] SurfaceCover { get; private set; }
        public bool[] ClayOrPeat { get; private set; }
        public bool[] Gravel { get; private set; }
        public int[] SandOf { get; private set; }
        public int[] GravelOf { get; private set; }
        public int GlacierIce { get; private set; }

        /// <summary>
        /// Chooses each material's block. A saved world keeps the blocks it was generated with whenever they still exist (adding
        /// or updating Geology Additions never changes an existing world); new worlds prefer provider assets that exist, then
        /// Earth's own copy of the rock (gneiss, schist, dolostone), then the vanilla stand-in. The fingerprint is informational:
        /// a change is logged and the new value stored. False (logged) when a material has no block in this game version.
        /// </summary>
        public static RockBlocks Resolve(ICoreServerAPI api, ILogger log, EarthRoot core, EarthParams p, RegionalGeologyCatalog catalog, string gridText, string rulesText)
        {
            var r = new RockBlocks();
            var saved = ParseSignature(p.GeologyProviderSignature);
            var legacy = new List<string> { "rules=" + p.GeologyRulesVersion, "data=" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(gridText + rulesText))) };
            var current = new List<string> { "rules=" + p.GeologyRulesVersion, "data=" + catalog.Fingerprint };
            var proxies = new List<string>();
            var blocks = new int[catalog.Materials.Count];
            for (int i = 0; i < catalog.Materials.Count; i++)
            {
                var m = catalog.Materials[i];
                bool providerOn = m.Provider != null && api.ModLoader.IsModEnabled(m.Provider);
                // what 0.12 computed, only to recognise an unchanged 0.12 fingerprint without rewriting it
                string legacySelected = m.Vanilla;
                if (providerOn)
                {
                    legacy.Add(m.Provider + "=" + api.ModLoader.Mods.FirstOrDefault(mod => mod.Info?.ModID == m.Provider)?.Info?.Version);
                    if (m.Asset != null && BlockId(api, m.Asset) > 0) legacySelected = m.Asset;
                }
                legacy.Add(m.Id + "=" + legacySelected);
                string chosen = null;
                if (saved.TryGetValue(m.Id, out string savedCode))
                {
                    if (BlockId(api, savedCode) > 0) chosen = savedCode;
                    else
                    {
                        log.Warning("Earth geology: '{0}' was generated as {1} in this world, but that block no longer exists (provider removed?). New chunks fall back; expect a visible change where they meet existing chunks.", m.Id, savedCode);
                        r.lost.Add(m.Id + " was " + savedCode);
                    }
                }
                if (chosen == null && providerOn && m.Asset != null)
                {
                    if (BlockId(api, m.Asset) > 0) chosen = m.Asset;
                    else log.Warning("Earth geology: {0} is enabled but provides no {1}; '{2}' uses vanilla {3}.", m.Provider, m.Asset, m.Id, m.Vanilla);
                }
                // Earth's own copy of the rock (patches ground-*-rock.json, with ore blocks and deposit hosts copied from the
                // stand-in), for new worlds only: a saved world keeps the block it recorded above
                if (chosen == null && !providerOn && m.Asset != null && BlockId(api, m.Asset) > 0) chosen = m.Asset;
                chosen ??= m.Vanilla;
                int id = BlockId(api, chosen);
                if (id <= 0)
                {
                    log.Error("Earth geology: material {0} for '{1}' does not exist in this game version; regional geology is off for this session.", chosen, m.Id);
                    return null;
                }
                blocks[i] = id;
                current.Add(m.Id + "=" + chosen);
                if (m.Asset != null && chosen == m.Vanilla) proxies.Add(m.Id + "→" + m.Vanilla);
            }
            r.Material = blocks;
            r.Proxies = proxies.Count == 0 ? "provider-specific rocks" : string.Join(", ", proxies);
            string legacySignature = string.Join(";", legacy.Distinct().OrderBy(s => s, StringComparer.Ordinal));
            string signature = string.Join(";", current.Distinct().OrderBy(s => s, StringComparer.Ordinal));
            string stored = p.GeologyProviderSignature;
            if (string.IsNullOrEmpty(stored)) { p.GeologyProviderSignature = signature; core.SaveParams(); }
            else if (stored != signature && stored != legacySignature)
            {
                log.Warning("Earth geology: the geology data/material fingerprint differs from the one saved with this world. Generation continues with the world's saved rules v{0} and saved materials; the new fingerprint is stored. Already generated chunks are unchanged. Saved: {1}; now: {2}",
                    p.GeologyRulesVersion, Brief(stored), Brief(signature));
                p.GeologyProviderSignature = signature;
                core.SaveParams();
            }
            r.BuildTables(api, catalog);
            return r;
        }

        static string Brief(string signature) => string.Join(";", (signature ?? "").Split(';').Where(s => s.StartsWith("data=", StringComparison.Ordinal) || s.StartsWith("rules=", StringComparison.Ordinal)).Select(s => s.Length > 20 ? s.Substring(0, 20) + "…" : s));
        static Dictionary<string, string> ParseSignature(string signature)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(signature)) return map;
            foreach (string part in signature.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string key = part.Substring(0, eq), value = part.Substring(eq + 1);
                if (value.Contains(':')) map[key] = value; // material entries carry a domain-qualified block code
            }
            return map;
        }
        static int BlockId(ICoreServerAPI api, string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return 0;
            try { return api.World.GetBlock(new AssetLocation(code))?.Id ?? 0; }
            catch (Exception) { return 0; }
        }

        void BuildTables(ICoreServerAPI api, RegionalGeologyCatalog catalog)
        {
            int count = api.World.Blocks.Count;
            var replace = new bool[count]; var rock = new bool[count]; var cover = new bool[count]; var clayPeat = new bool[count]; var gravel = new bool[count];
            var sand = new int[count]; var grav = new int[count];
            var preserve = new HashSet<string>(catalog.Preserve, StringComparer.Ordinal);
            foreach (var block in api.World.Blocks)
            {
                if (block?.Code == null || block.Id <= 0 || block.Id >= count) continue;
                string path = block.Code.Path;
                // EarthOres replaces unrestricted bauxite strata separately when regional ores is enabled
                rock[block.Id] = path.StartsWith(RockPrefix, StringComparison.Ordinal);
                replace[block.Id] = rock[block.Id] && !preserve.Contains(path);
                cover[block.Id] = path.StartsWith(SoilPrefix, StringComparison.Ordinal) || path.StartsWith(SandPrefix, StringComparison.Ordinal) || path.StartsWith(GravelPrefix, StringComparison.Ordinal);
                clayPeat[block.Id] = path.StartsWith(RawClayPrefix, StringComparison.Ordinal) || path.StartsWith(PeatPrefix, StringComparison.Ordinal);
                if (rock[block.Id])
                {
                    string suffix = path.Substring(RockPrefixLength);
                    sand[block.Id] = api.World.GetBlock(new AssetLocation(block.Code.Domain, SandPrefix + suffix))?.Id ?? 0;
                    grav[block.Id] = api.World.GetBlock(new AssetLocation(block.Code.Domain, GravelPrefix + suffix))?.Id ?? 0;
                    if (grav[block.Id] > 0 && grav[block.Id] < count) gravel[grav[block.Id]] = true;
                }
            }
            // rules 5 (EA-0190): a rock without its own sand or gravel takes its stand-in's (RockLayers)
            foreach (var (r, stand) in RockLayers.Pairs(catalog, Material))
            {
                if (sand[r] == 0) sand[r] = sand[stand];
                if (grav[r] == 0) grav[r] = grav[stand];
            }
            ReplaceRock = replace; IsRock = rock; SurfaceCover = cover; ClayOrPeat = clayPeat; Gravel = gravel; SandOf = sand; GravelOf = grav;
            GlacierIce = BlockId(api, "game:glacierice");
        }
    }
}
