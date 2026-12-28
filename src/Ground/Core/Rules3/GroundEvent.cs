using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Ground-column events in chronological order.</summary>
    public enum GroundEventKind : byte
    {
        Bedrock, Weathering, Glaciation, IceRetreat, ColdGround, Rivers, LakesSeas, Wind, Ash, Slopes, Peat, Crusts, Soil,
    }

    /// <summary>An event that adds or removes deposits on a column's plan.</summary>
    public abstract class GroundEvent
    {
        /// <summary>Rules-file names indexed by GroundEventKind.</summary>
        public static readonly string[] Names =
            { "bedrock", "weathering", "glaciation", "ice-retreat", "cold-ground", "rivers", "lakes-seas", "wind", "ash", "slopes", "peat", "crusts", "soil" };

        public static GroundEventKind Parse(string name)
        {
            int i = Array.IndexOf(Names, name);
            return i >= 0 ? (GroundEventKind)i : throw new FormatException("unknown ground event '" + name + "'");
        }

        public static string NameOf(GroundEventKind kind) => Names[(int)kind];

        public abstract GroundEventKind Kind { get; }
        public string Name => NameOf(Kind);

        public static readonly string[] SurfaceNames = { "land", "beach", "riverbed", "lake", "sea" };

        HashSet<string> surfaces;

        protected void ReadSurfaces(JsonElement section)
        {
            if (!section.TryGetProperty("surfaces", out var su)) return;
            surfaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (var x in su.EnumerateArray())
            {
                string n = x.GetString();
                if (Array.IndexOf(SurfaceNames, n) < 0) throw new FormatException($"ground rules 3: {Name} names unknown surface '{n}'");
                surfaces.Add(n);
            }
        }

        public bool ActsOn(in GroundPlace p) => surfaces == null || surfaces.Contains(p.SurfaceName);

        public abstract void Act(in GroundContext c, ref GroundSample s);
    }
}
