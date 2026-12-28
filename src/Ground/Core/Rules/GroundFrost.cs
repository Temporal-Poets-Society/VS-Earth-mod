using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    sealed class GroundFrost
    {
        readonly GroundCondition when;
        /// <summary>The active layer's depth (m): the cover above it thaws each summer.</summary>
        public readonly double BelowMetres;
        readonly int[] frozenTo;

        internal GroundFrost(JsonElement root, GroundMaterials materials)
        {
            frozenTo = new int[materials.Count];
            Array.Fill(frozenTo, -1);
            if (root.TryGetProperty("frozen", out var fz))
            {
                when = GroundCondition.Parse(fz);
                BelowMetres = fz.GetProperty("belowMetres").GetDouble();
                foreach (var f in fz.GetProperty("materials").EnumerateObject()) frozenTo[materials.Index(f.Name)] = materials.Index(f.Value.GetString());
            }
        }

        /// <summary>Whether the ground at the place is permafrost.</summary>
        public bool Holds(GroundData data, long seed, double lat, double lon, in GroundPlace place, string soil)
            => when != null && when.Holds(data, seed, lat, lon, place, soil);

        /// <summary>The frozen variant of a loose material, -1 for one that does not freeze.</summary>
        public int FrozenOf(int material) => frozenTo[material];

        /// <summary>Each loose material that freezes below the active layer, with the material it becomes there.</summary>
        public IEnumerable<(int Material, int Frozen)> Pairs()
        {
            for (int m = 0; m < frozenTo.Length; m++) if (frozenTo[m] >= 0) yield return (m, frozenTo[m]);
        }
    }
}
