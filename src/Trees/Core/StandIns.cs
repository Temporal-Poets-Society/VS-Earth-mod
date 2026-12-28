using System;
using System.Collections.Generic;
using System.Linq;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0339) The game's trees that stand for several species, each with the installed mods' trees for some of those species, by population: the
    /// game's fir stands for every fir and spruce, Wildcraft Trees' spruce is a real one. Where a real tree lives, its stand-in makes room.
    /// Between two mods nobody steps aside.
    /// </summary>
    internal sealed class StandIns
    {
        public static readonly StandIns None = new(Array.Empty<(int, int[])>());
        readonly (int StandIn, int[] Real)[] pairs;
        StandIns((int, int[])[] pairs) => this.pairs = pairs;

        public static StandIns Of(IEnumerable<RegionalTreeCatalog.Rule> rules)
        {
            var species = rules.Where(r => r.Kind == null && !r.Cultivated && r.TaxonIds.Length > 0).GroupBy(r => r.Population)
                .Select(g => (Population: g.Key, Game: g.All(r => r.Provider == "vanilla"), Taxa: g.First().TaxonIds.ToHashSet(StringComparer.Ordinal))).ToArray();
            return new(species.Where(a => a.Game).Select(a => (a.Population, species.Where(b => !b.Game && b.Taxa.IsProperSubsetOf(a.Taxa)).Select(b => b.Population).ToArray()))
                .Where(a => a.Item2.Length > 0).ToArray());
        }

        /// <summary>Those among the registered trees.</summary>
        public StandIns Among(HashSet<int> registered)
            => new(pairs.Where(s => registered.Contains(s.StandIn)).Select(s => (s.StandIn, s.Real.Where(registered.Contains).ToArray())).Where(s => s.Item2.Length > 0).ToArray());

        /// <summary>Whether a stand-in covers this tree too.</summary>
        public bool Cover(int population) => pairs.Any(s => Array.IndexOf(s.Real, population) >= 0);

        /// <summary>Whether a real tree of this stand-in's kind is among the populations the stamp marks: then the stand-in isn't a missing kind.</summary>
        public bool RealStands(int standIn, int[] stamps, int stamp)
        {
            foreach (var pair in pairs)
                if (pair.StandIn == standIn) foreach (int p in pair.Real) if (stamps[p] == stamp) return true;
            return false;
        }

        /// <summary>
        /// The stand-ins' weights go to the real trees, as far as those are at home (<paramref name="native"/> against the stand-in's): together the
        /// real ones get at least the weight the stand-in had. A pack's spruce had weight 16 beside the game's fir at 100, so Finland's spruce
        /// forests were fir. At the edge of the real trees' range both grow. All by population; the stamp marks those that may grow here.
        /// </summary>
        public void HandOver(float[] weight, float[] native, int[] stamps, int stamp)
        {
            foreach (var (standIn, real) in pairs)
            {
                if (stamps[standIn] != stamp) continue;
                float home = 0, theirs = 0;
                foreach (int p in real)
                    if (stamps[p] == stamp) { home = Math.Max(home, native[p]); theirs += weight[p]; }
                if (theirs <= 0) continue;
                float given = weight[standIn] * Math.Min(1, home / native[standIn]);
                weight[standIn] -= given;
                if (given > theirs)
                    foreach (int p in real) if (stamps[p] == stamp) weight[p] *= given / theirs;
            }
        }
    }
}
