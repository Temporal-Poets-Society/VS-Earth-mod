using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Every species that has a range map, in groups after taxonomy (assets/earth/config/species.json, made by
    /// tools/species). It knows no mod. Plain arrays, so that a mod without a reference to Earth can read them.</summary>
    public sealed class SpeciesList
    {
        public const string Asset = "earth:config/species.json";

        /// <summary>The groups, each after the one it is in (<see cref="GroupParents"/>; -1: none).</summary>
        public string[] GroupIds { get; }
        public string[] GroupNames { get; }
        public int[] GroupParents { get; }

        /// <summary>Per species its everyday name; its scientific name where it has none.</summary>
        public string[] Names { get; }
        /// <summary>Per species its scientific name; the tree of the game that stands for several has them all, with commas.</summary>
        public string[] Scientific { get; }
        public string[] Families { get; }
        /// <summary>Per species its group, the innermost one.</summary>
        public int[] Groups { get; }
        /// <summary>Per species its keys in the range file: several where two catalogues have it, or a tree has several shapes.</summary>
        public string[][] Ranges { get; }
        public int Count => Names.Length;

        readonly Dictionary<string, int> byRange = new(StringComparer.Ordinal);

        /// <summary>The species that a key of the range file belongs to; -1: none.</summary>
        public int Find(string range) => range != null && byRange.TryGetValue(range, out int i) ? i : -1;

        public SpeciesList(string json)
        {
            using var file = JsonDocument.Parse(json);
            var groups = file.RootElement.GetProperty("groups").EnumerateArray().ToArray();
            GroupIds = Array.ConvertAll(groups, g => g.GetProperty("id").GetString());
            GroupNames = Array.ConvertAll(groups, g => g.GetProperty("name").GetString());
            GroupParents = new int[groups.Length];
            for (int i = 0; i < groups.Length; i++) GroupParents[i] = groups[i].TryGetProperty("in", out var p) ? Group(p.GetString(), i) : -1;

            var species = file.RootElement.GetProperty("species").EnumerateArray().ToArray();
            Scientific = Array.ConvertAll(species, s => string.Join(", ", s.GetProperty("scientific").EnumerateArray().Select(n => n.GetString())));
            Names = species.Select((s, i) => s.TryGetProperty("name", out var n) ? n.GetString() : Scientific[i]).ToArray();
            Families = Array.ConvertAll(species, s => s.GetProperty("family").GetString());
            Groups = Array.ConvertAll(species, s => Group(s.GetProperty("group").GetString(), groups.Length));
            Ranges = Array.ConvertAll(species, s => s.GetProperty("ranges").EnumerateArray().Select(r => r.GetString()).ToArray());
            for (int i = 0; i < Ranges.Length; i++)
                foreach (string range in Ranges[i])
                    if (!byRange.TryAdd(range, i)) throw new FormatException("species.json: " + range + " is in two groups");
        }

        int Group(string id, int before)
            => Array.IndexOf(GroupIds, id, 0, before) is >= 0 and int i ? i : throw new FormatException("species.json: no group " + id + " before its members");
    }
}
