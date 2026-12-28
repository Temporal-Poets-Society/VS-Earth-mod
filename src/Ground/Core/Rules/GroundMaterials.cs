using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Ground material names, candidate block codes and compaction rules.</summary>
    public sealed class GroundMaterials
    {
        /// <summary>Material names in rules order; a material is its index here everywhere else.</summary>
        public readonly string[] Names;
        /// <summary>Each material's candidate block codes, first that exists wins.</summary>
        public readonly string[][] Candidates;
        public readonly int Topsoil, Peat, BeachSand;
        readonly double[] compactBelow;
        readonly int[] compactTo;

        internal GroundMaterials(JsonElement root)
        {
            var names = new List<string>(); var cands = new List<string[]>();
            foreach (var m in root.GetProperty("materials").EnumerateObject())
            {
                names.Add(m.Name);
                cands.Add(m.Value.EnumerateArray().Select(e => e.GetString()).ToArray());
            }
            Names = names.ToArray(); Candidates = cands.ToArray();
            Topsoil = Index("topsoil"); Peat = Index("peat"); BeachSand = Index("beach-sand");

            compactBelow = new double[Names.Length]; compactTo = new int[Names.Length];
            Array.Fill(compactBelow, double.PositiveInfinity); Array.Fill(compactTo, -1);
            if (root.TryGetProperty("compaction", out var comp))
                foreach (var c in comp.EnumerateObject())
                    if (c.Value.ValueKind == JsonValueKind.Object)
                    {
                        int m = Index(c.Name);
                        compactBelow[m] = c.Value.GetProperty("belowMetres").GetDouble(); compactTo[m] = Index(c.Value.GetProperty("m").GetString());
                    }
        }

        public int Count => Names.Length;

        /// <summary>The material of this name; a rules file naming an undefined one is refused.</summary>
        public int Index(string name)
        {
            int i = Array.IndexOf(Names, name);
            if (i < 0) throw new KeyNotFoundException("ground rules use undefined material '" + name + "'");
            return i;
        }

        /// <summary>The material of this name, -1 when the rules have none (optional materials).</summary>
        public int IndexOrNone(string name) => Array.IndexOf(Names, name);

        /// <summary>Depth in metres below which the material compacts; +∞ when it never does.</summary>
        public double CompactBelow(int material) => compactBelow[material];
        /// <summary>The rock the material compacts to, or -1 for none.</summary>
        public int CompactTo(int material) => compactTo[material];

        internal void CompactSplit<TState>(int material, double from, double to, TState state,
            Action<TState, int, double, double, bool> emit)
        {
            int rock = CompactTo(material);
            double below = CompactBelow(material);
            if (rock >= 0 && to > below)
            {
                if (from < below) emit(state, material, from, below, false);
                emit(state, rock, Math.Max(from, below), to, true);
                return;
            }
            emit(state, material, from, to, false);
        }

        internal void WalkCover<TState>(GroundLayer[] layers, double lat, double lon, double start, double metres, double top,
            long seed, int salt, bool frozen, Func<int, int> frozenOf, double frostBelowMetres,
            TState state, Action<TState, int, double, double, bool> emit)
        {
            double end = start + metres, used = start;
            for (int i = 0; i < layers.Length && used < end; i++)
            {
                double t = i == layers.Length - 1 ? end - used
                    : Math.Min(layers[i].Share * metres * layers[i].VaryAt(lat, lon, seed, salt + i), layers[i].Max);
                t = Math.Min(t, end - used);
                double from = used;
                used += t;
                if (used <= top) continue;
                from = Math.Max(from, top);
                int m = layers[i].Material, f = frozen ? frozenOf(m) : -1;
                if (f >= 0 && used > frostBelowMetres)
                {
                    // frozen down to where the material turns to rock anyway (compaction)
                    double f0 = Math.Max(from, frostBelowMetres), f1 = Math.Min(used, CompactBelow(m));
                    if (from < frostBelowMetres) CompactSplit(m, from, frostBelowMetres, state, emit);
                    if (f1 > f0) CompactSplit(f, f0, f1, state, emit);
                    if (used > Math.Max(f0, f1)) CompactSplit(m, Math.Max(f0, f1), used, state, emit);
                }
                else CompactSplit(m, from, used, state, emit);
            }
        }

        internal GroundLayer[] ParseLayers(JsonElement arr) => arr.EnumerateArray().Select(e => new GroundLayer
        {
            Material = Index(e.GetProperty("m").GetString()),
            Share = e.TryGetProperty("share", out var s) ? s.GetDouble() : 0,
            Max = e.TryGetProperty("max", out var x) ? x.GetDouble() : double.PositiveInfinity,
            Vary = e.TryGetProperty("vary", out var v) ? v.GetDouble() : 0,
            Metres = e.TryGetProperty("metres", out var mm) ? mm.GetDouble() : 0,
            Lith = e.TryGetProperty("lith", out var l) ? l.GetString() : null,
            Name = e.TryGetProperty("name", out var n) ? n.GetString() : null,
        }).ToArray();
    }

    sealed class GroundLayer
    {
        // Layer shares vary over the same frozen geographic wavelengths.
        const double ShareLongitudeDegrees = .045, ShareLatitudeDegrees = .03;
        const int ShareSaltBase = 5100;
        public int Material;
        public double Share, Max = double.PositiveInfinity, Vary, Metres;
        public string Lith, Name;

        /// <summary>The positional share factor (1 ± Vary), with smooth 5 km by 3 km noise different per salt.</summary>
        public double VaryAt(double lat, double lon, long seed, int salt)
            => Vary <= 0 ? 1 : 1 + Vary * (StableHash.Noise(lon / ShareLongitudeDegrees, lat / ShareLatitudeDegrees, seed, ShareSaltBase + salt) * 2 - 1);
    }
}
