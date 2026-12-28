using System;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Two ends of a range.</summary>
    public readonly record struct FromTo(double From, double To)
    {
        public double At(double part) => From + (To - From) * part;
        public double Middle => At(.5);
    }

    /// <summary>One kind of deposit, as its file in assets/earth/config/ore-types says: what it gives, where it may lie, its shape.</summary>
    public sealed class RealOreKind
    {
        /// <summary>The file's name, such as tin-veins.</summary>
        public string Name { get; init; }
        /// <summary>The map of levels it follows.</summary>
        public string Map { get; init; }
        /// <summary>Coal only: the kind of coal, which each basin takes from its nearest coalfield.</summary>
        public string Coal { get; init; }
        /// <summary>Words of a place's name that this kind needs, such as red for red marble; empty for most.</summary>
        public string[] Named { get; init; }
        /// <summary>What it gives. Kinds that give the same share the spots and the known places.</summary>
        public string Resource { get; init; }
        /// <summary>The ore block; {rock} stands for the rock it lies in, * for the grade.</summary>
        public string Ore { get; init; }
        /// <summary>The block of the part of a body that is not ore; null leaves the rock.</summary>
        public string Rest { get; init; }
        public string[] Grades { get; init; }
        /// <summary>The rock it may replace.</summary>
        public string[] Hosts { get; init; }
        public Size Scattered { get; init; }
        public Size Known { get; init; }
        /// <summary>Its own chance numbers, from its name, so another file never changes where it lies.</summary>
        public int Salt { get; init; }

        /// <summary>The size of a body in blocks, and how deep its top lies.</summary>
        public sealed record Size
        {
            public FromTo Long { get; init; }
            public FromTo Broad { get; init; }
            public FromTo Tall { get; init; }
            /// <summary>The depth of its top below the ground.</summary>
            public FromTo Top { get; init; }
            /// <summary>Blocks it moves sideways for each block down.</summary>
            public double Lean { get; init; }
            /// <summary>The share of its blocks that are ore.</summary>
            public double Filled { get; init; }
            /// <summary>The share of its top that has worn away.</summary>
            public double Worn { get; init; }
            /// <summary>Known places: blocks between the middles of two bodies.</summary>
            public double Apart { get; init; }
        }

        public static RealOreKind Read(string name, string json)
        {
            using var file = JsonDocument.Parse(json);
            var at = file.RootElement;
            string Text(string key) => at.TryGetProperty(key, out var v) ? v.GetString() : null;
            string[] List(string key) => at.TryGetProperty(key, out var v) ? v.EnumerateArray().Select(i => i.GetString()).ToArray() : Array.Empty<string>();
            return new RealOreKind
            {
                Name = name, Map = Text("map"), Coal = Text("kind"), Named = List("named"), Resource = Text("resource"), Ore = Text("ore"), Rest = Text("rest"),
                Grades = List("grades"), Hosts = List("hosts"), Scattered = ReadSize(at.GetProperty("scattered")), Known = ReadSize(at.GetProperty("known")), Salt = SaltOf(name)
            };
        }

        static Size ReadSize(JsonElement at)
        {
            double Number(string key) => at.TryGetProperty(key, out var v) ? v.GetDouble() : 0;
            FromTo Range(string key) { var v = at.GetProperty(key); return new FromTo(v[0].GetDouble(), v[1].GetDouble()); }
            return new Size { Long = Range("long"), Broad = Range("broad"), Tall = Range("tall"), Top = Range("top"), Lean = Number("lean"), Filled = Number("filled"), Worn = Number("worn"), Apart = Number("apart") };
        }

        /// <summary>The same number for the same name on every machine (FNV-1a).</summary>
        static int SaltOf(string name)
        {
            uint hash = 2166136261;
            foreach (char c in name) hash = unchecked((hash ^ c) * 16777619);
            return (int)(hash & 0x7fffffff);
        }
    }

    /// <summary>A row of chance numbers for one thing, the same every time it is asked.</summary>
    internal struct Draws
    {
        readonly long seed;
        readonly int a, b, c;
        int next;
        public Draws(long seed, int a, int b, int c) { this.seed = seed; this.a = a; this.b = b; this.c = c; next = 0; }
        public double Next() => StableHash.Unit(seed, a, b, c, next++);
        /// <summary>A second row for the same thing. Not by another seed: one that differs in its last bits gives the same numbers in another order.</summary>
        public Draws Second() => new(seed, a, b ^ 1 << 30, c);
    }
}
