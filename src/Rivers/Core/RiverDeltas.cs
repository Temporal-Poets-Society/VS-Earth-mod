using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// Delta branches (worlds with EarthParams.RiverDeltas): HydroRIVERS is a tree, so where a river splits into branches the
    /// whole river goes down one of them and the others are small local streams, or missing. The Mekong's main stem crosses
    /// from the Tiền to the Bassac at Vàm Nao and takes all of its 15 000 m³/s down the Bassac (54 blocks wide in a 204 800
    /// ring, a straight canal across the delta), while the Tiền below Vàm Nao is a 20-90 m³/s stream.
    /// Each delta in <see cref="All"/> names the point on the main stem where it splits and its branches, each found by its
    /// mouth (the river ending nearest to it): every reach of the branch's main chain gets its share of the discharge at the
    /// split, its head is led to the split point (through optional points on the way) at the split's level, and the main
    /// stem below the split keeps what is left. A branch the data leaves out (<see cref="Branch.OwnCourse"/>) becomes a new reach at
    /// the end of the list. The reaches keep their indices.
    /// </summary>
    public static class RiverDeltas
    {
        /// <summary>Version of these rules, stored per world (EarthParams.RiverDeltas; 0: none): 1 the Mekong; 2 also the
        /// Mississippi's Atchafalaya (EA-0179); 3 also the Nile's Damietta branch (EA-0185). A world applies the deltas of its version and before (Delta.Since).</summary>
        public const int Version = 3;
        /// <summary>How far (degrees) the split point and a branch's mouth may be from the river data.</summary>
        const double SplitReach = 0.05, MouthReach = 0.08;

        public sealed class Branch
        {
            public string Name;
            public double MouthLat, MouthLon;
            /// <summary>Share of the discharge at the split.</summary>
            public double Share;
            /// <summary>Points (lat, lon) from the split to the head of the branch's chain in the river data, or none.</summary>
            public (double Lat, double Lon)[] Via = Array.Empty<(double, double)>();
            /// <summary>The river data has no reach for it: Via and the mouth are its whole course, a reach of its own.</summary>
            public bool OwnCourse;
        }

        public sealed class Delta
        {
            public string Name;
            public double SplitLat, SplitLon;
            public Branch[] Branches;
            /// <summary>The delta rules version that added it: a world of an older version leaves it out.</summary>
            public int Since = 1;
        }

        /// <summary>The deltas, applied in this order (a later split can be on a branch of an earlier one), read from the embedded
        /// data/river-deltas-1.tsv. At Vàm Nao the Tiền and Hậu (Bassac) carry about half each; the Tiền carries about 85% above
        /// it and the Vàm Nao channel moves a third across. Old River gives the Atchafalaya 30% of the Mississippi's and Red
        /// River's combined water, the share its control structure keeps since 1963 (EA-0179, version 2). The river tree gives
        /// all of it to the Mississippi at the Red's 30.985 N confluence, leaving the Atchafalaya a 20-240 m³/s stream from
        /// Simmesport to Atchafalaya Bay; its head follows the Old River's 13 km at the split's level. The Nile's Damietta branch
        /// (version 3) is not in the river data at all; it takes a little over a third of the river, the Rosetta branch the rest.</summary>
        public static readonly Delta[] All = ReadDeltas();

        public sealed class Result
        {
            public List<RiverReach> Reaches;
            public readonly List<string> Report = new List<string>();
        }

        /// <param name="version">The world's delta rules (EarthParams.RiverDeltas): the deltas added by then.</param>
        public static Result Apply(List<RiverReach> reaches, int version = Version, Delta[] deltas = null)
        {
            var res = new Result { Reaches = new List<RiverReach>(reaches) };
            var list = res.Reaches;
            int nr = list.Count;
            // reaches flowing into each reach (built once: the deltas change no Next)
            var into = new List<int>[nr];
            for (int r = 0; r < nr; r++)
            {
                int n = list[r].Next;
                if (n >= 0 && n < nr) (into[n] ??= new List<int>()).Add(r);
            }

            foreach (var d in deltas ?? All)
            {
                if (d.Since > version) continue;
                // the main stem at the split: the biggest river there
                int r0 = -1, k0 = -1;
                double bestQ = 0, bestD = double.MaxValue;
                double cosS = Math.Cos(d.SplitLat * Math.PI / 180);
                for (int r = 0; r < nr; r++)
                {
                    var re = list[r];
                    if (re.Q < bestQ) continue;
                    for (int k = 0; k < re.Lat.Length; k++)
                    {
                        double dd = Dist(re.Lat[k], re.Lon[k], d.SplitLat, d.SplitLon, cosS);
                        if (dd > SplitReach) continue;
                        if (re.Q > bestQ || dd < bestD) { bestQ = re.Q; bestD = dd; r0 = r; k0 = k; }
                    }
                }
                if (r0 < 0)
                {
                    res.Report.Add($"{d.Name}: no river at the split {d.SplitLat:0.###},{d.SplitLon:0.###}");
                    continue;
                }
                var main = new HashSet<int>();
                for (int r = r0, guard = 0; r >= 0 && guard < nr && main.Add(r); r = list[r].Next, guard++) { }
                double qs = list[r0].Q;
                short levelS = list[r0].Level[k0];
                float splitLat = list[r0].Lat[k0], splitLon = list[r0].Lon[k0];

                double taken = 0;
                foreach (var b in d.Branches)
                {
                    if (b.OwnCourse)
                    {
                        list.Add(Course(b, r0, splitLat, splitLon, levelS, (float)(b.Share * qs)));
                        taken += b.Share;
                        res.Report.Add($"{d.Name}: {b.Name}: its own course of {b.Via.Length + 2} points, {b.Share * qs:0} m³/s");
                        continue;
                    }
                    // the branch: the river ending nearest to its mouth (not the main stem)
                    int m = -1;
                    double md = MouthReach;
                    double cosM = Math.Cos(b.MouthLat * Math.PI / 180);
                    for (int r = 0; r < nr; r++)
                    {
                        var re = list[r];
                        if (re.Next >= 0 || main.Contains(r)) continue;
                        int n = re.Lat.Length;
                        double dd = Dist(re.Lat[n - 1], re.Lon[n - 1], b.MouthLat, b.MouthLon, cosM);
                        if (dd < md) { md = dd; m = r; }
                    }
                    if (m < 0)
                    {
                        res.Report.Add($"{d.Name}: {b.Name}: no river ends near {b.MouthLat:0.###},{b.MouthLon:0.###}; its share stays on the main stem");
                        continue;
                    }
                    // its main chain, mouth to head (the biggest reach flowing in each time)
                    var chain = new List<int> { m };
                    var seen = new HashSet<int> { m };
                    for (int cur = m; into[cur] != null;)
                    {
                        int up = -1;
                        foreach (int i in into[cur]) if (!main.Contains(i) && !seen.Contains(i) && (up < 0 || list[i].Q > list[up].Q)) up = i;
                        if (up < 0) break;
                        chain.Add(up);
                        seen.Add(up);
                        cur = up;
                    }
                    float add = (float)(b.Share * qs);
                    foreach (int r in chain) RiverReach.Own(list, reaches, r).Q += add;
                    // the head led to the split (through the points on the way), at the split's level
                    var head = RiverReach.Own(list, reaches, chain[chain.Count - 1]);
                    int extra = 1 + b.Via.Length;
                    var lat = new float[head.Lat.Length + extra];
                    var lon = new float[lat.Length];
                    var lev = new short[lat.Length];
                    var fix = new bool[lat.Length];
                    lat[0] = splitLat; lon[0] = splitLon;
                    for (int i = 0; i < b.Via.Length; i++) { lat[1 + i] = (float)b.Via[i].Lat; lon[1 + i] = (float)b.Via[i].Lon; }
                    for (int i = 0; i < extra; i++) lev[i] = levelS;
                    Array.Copy(head.Lat, 0, lat, extra, head.Lat.Length);
                    Array.Copy(head.Lon, 0, lon, extra, head.Lon.Length);
                    Array.Copy(head.Level, 0, lev, extra, head.Level.Length);
                    Array.Copy(head.Fixed, 0, fix, extra, head.Fixed.Length);
                    // (0063: the points led to the split have no measured width)
                    if (head.Width != null)
                    {
                        var wid = new byte[lat.Length];
                        Array.Copy(head.Width, 0, wid, extra, head.Width.Length);
                        head.Width = wid;
                    }
                    head.Lat = lat; head.Lon = lon; head.Level = lev; head.Fixed = fix;
                    // the branch's water never above the split's (a local stream may start higher)
                    short top = levelS;
                    for (int c = chain.Count - 1; c >= 0; c--)
                    {
                        var re = RiverReach.Own(list, reaches, chain[c]);
                        if (!ReferenceEquals(re.Level, lev)) re.Level = (short[])re.Level.Clone();
                        for (int i = 0; i < re.Level.Length; i++)
                        {
                            if (re.Level[i] > top) re.Level[i] = top;
                            top = re.Level[i];
                        }
                    }
                    taken += b.Share;
                    res.Report.Add($"{d.Name}: {b.Name}: {chain.Count} reaches from {head.Lat[extra]:0.###},{head.Lon[extra]:0.###} to " +
                        $"{list[m].Lat[list[m].Lat.Length - 1]:0.###},{list[m].Lon[list[m].Lon.Length - 1]:0.###}, +{add:0} m³/s (now {list[m].Q:0} at the mouth)");
                }
                if (taken <= 0) continue;
                float keep = (float)Math.Max(0, 1 - taken);
                foreach (int r in main) RiverReach.Own(list, reaches, r).Q *= keep;
                res.Report.Add($"{d.Name}: main stem below the split {qs:0} -> {qs * keep:0} m³/s ({main.Count} reaches)");
            }
            return res;
        }

        /// <summary>Gives each branch with a course of its own its river's flow from moist catchments (TerrainModel.WetSourceFlow) in the same
        /// part of its own flow as below the split: no reach flows into it, so by itself it would dry up in a desert.</summary>
        public static void ShareWetSource(IReadOnlyList<RiverReach> reaches, double[] wetSource)
        {
            for (int r = 0; r < reaches.Count && r < wetSource.Length; r++)
                if (reaches[r].BranchOf is >= 0 and var from) wetSource[r] = reaches[from].Q > 0 ? wetSource[from] * (reaches[r].Q / reaches[from].Q) : 0;
        }

        /// <summary>A branch's own course from the split to its mouth, its water falling evenly from the split's level to the sea.</summary>
        static RiverReach Course(Branch b, int from, float splitLat, float splitLon, short level, float q)
        {
            int n = b.Via.Length + 2;
            var re = new RiverReach { Q = q, BranchOf = from, Lat = new float[n], Lon = new float[n], Level = new short[n], Fixed = new bool[n] };
            re.Lat[0] = splitLat; re.Lon[0] = splitLon;
            for (int i = 0; i < b.Via.Length; i++) { re.Lat[i + 1] = (float)b.Via[i].Lat; re.Lon[i + 1] = (float)b.Via[i].Lon; }
            re.Lat[n - 1] = (float)b.MouthLat; re.Lon[n - 1] = (float)b.MouthLon;
            double cos = Math.Cos(splitLat * Math.PI / 180);
            var along = new double[n];
            for (int i = 1; i < n; i++) along[i] = along[i - 1] + Dist(re.Lat[i], re.Lon[i], re.Lat[i - 1], re.Lon[i - 1], cos);
            for (int i = 0; i < n; i++) re.Level[i] = (short)Math.Floor(level * (1 - along[i] / along[n - 1]) + .5);
            return re;
        }

        static double Dist(double lat, double lon, double lat0, double lon0, double cos)
        {
            double dx = Geo.Wrap180(lon - lon0) * cos, dz = lat - lat0;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        static Delta[] ReadDeltas()
        {
            var table = TsvTable.Open("river-deltas-1.tsv", "kind\tname\tlat\tlon\tshare\tsince");
            var deltas = new List<Delta>();
            var branches = new List<Branch>();
            var via = new List<(double Lat, double Lon)>();
            void Empty(string[] f, params int[] fields)
            {
                foreach (int k in fields) if (f[k].Length != 0) throw table.Error($"a {f[0]} row must leave field {k + 1} empty");
            }
            void Finish(bool delta)
            {
                if (branches.Count > 0 && via.Count > 0) branches[^1].Via = via.ToArray();
                via.Clear();
                if (!delta || deltas.Count == 0) return;
                if (branches.Count == 0) throw table.Error($"delta '{deltas[^1].Name}' has no branches");
                deltas[^1].Branches = branches.ToArray();
                branches.Clear();
            }
            table.Rows(f =>
            {
                switch (f[0])
                {
                    case "delta":
                        Finish(true);
                        Empty(f, 4);
                        string name = table.Name(f[1]);
                        if (deltas.Exists(d => d.Name == name)) throw table.Error($"delta '{name}' appears twice");
                        double since = table.Number(f[5]);
                        if (since < 1 || since > int.MaxValue || since != Math.Floor(since)) throw table.Error("a delta's since must be a whole number from 1");
                        deltas.Add(new Delta { Name = name, SplitLat = table.Number(f[2]), SplitLon = table.Number(f[3]), Since = (int)since });
                        return f;
                    case "branch":
                    case "course":
                        if (deltas.Count == 0) throw table.Error("a branch must follow a delta");
                        Finish(false);
                        Empty(f, 5);
                        double share = table.Number(f[4]);
                        if (!(share > 0 && share <= 1)) throw table.Error("a branch's share must be above 0 and at most 1");
                        branches.Add(new Branch { Name = table.Name(f[1]), MouthLat = table.Number(f[2]), MouthLon = table.Number(f[3]), Share = share, OwnCourse = f[0] == "course" });
                        return null;
                    case "via":
                        if (branches.Count == 0) throw table.Error("a via must follow a branch");
                        Empty(f, 1, 4, 5);
                        via.Add((table.Number(f[2]), table.Number(f[3])));
                        return null;
                    default: throw table.Error($"unknown kind '{f[0]}'");
                }
            });
            Finish(true);
            return deltas.ToArray();
        }
    }
}
