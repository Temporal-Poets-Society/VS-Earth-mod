using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Which mods bring an animal or a plant of each species, by the lists that say what an animal or a block of the game
    /// and of each mod is. ("game": the game itself.)</summary>
    public static class SpeciesOwners
    {
        public const string Game = "game";
        /// <summary>The trees' catalogue calls the game so.</summary>
        const string TreesOfTheGame = "vanilla";

        /// <param name="fauna">fauna-species.json; the others are placement.json, regionalplants.json, regionaltrees.json and
        /// fauna-vanilla.json. A null is left out.</param>
        /// <returns>Per key of the range file the ids of the mods.</returns>
        public static Dictionary<string, string[]> Read(string placement, string plants, string trees, string vanilla, string fauna)
        {
            var owners = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            void Add(string range, string mod)
            {
                if (!owners.TryGetValue(range, out var mods)) owners[range] = mods = new SortedSet<string>(StringComparer.Ordinal);
                mods.Add(mod);
            }
            void Each(string json, string list, Action<JsonElement> entry)
            {
                if (json == null) return;
                using var file = JsonDocument.Parse(json);
                foreach (var e in file.RootElement.GetProperty(list).EnumerateArray()) entry(e);
            }
            static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            Each(placement, "mappings", m =>
            {
                Add(PlacementCatalogue.RangeKey + Text(m, "taxon"), Text(m, "provider"));
                if (Text(m, "also") is { } also) Add(PlacementCatalogue.RangeKey + also, Text(m, "provider"));
            });
            Each(plants, "rules", r => Add(PlacementCatalogue.RangeKey + Text(r, "id"), Text(r, "provider")));
            Each(trees, "entries", t => Add(RegionalTreeCatalog.KeyOf(t.GetProperty("generators")[0].GetString(), Text(t, "kind")), Text(t, "provider") is var p && p == TreesOfTheGame ? Game : p));
            Each(vanilla, "entries", a => { if (Text(a, "species") is { } s) Add(RegionalFaunaCatalog.AnimalKey + s, Game); });
            // (a collection's animals stand under their genus: the mod a player installs is the provider's "mod")
            var mods = new Dictionary<string, string>(StringComparer.Ordinal);
            Each(fauna, "providers", p => { if (Text(p, "mod") is { } mod) mods[Text(p, "id")] = mod; });
            Each(fauna, "entries", a => { if (Text(a, "species") is { } s) Add(RegionalFaunaCatalog.AnimalKey + s, mods.GetValueOrDefault(Text(a, "provider"), Text(a, "provider"))); });
            return owners.ToDictionary(o => o.Key, o => o.Value.ToArray(), StringComparer.Ordinal);
        }
    }
}
