using System;
using System.Collections.Generic;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// Lake rules 3 (EA-0229, decision 0113): the river courses' lake levels from the lakes the world draws.
    ///
    /// The course list holds a river's stations inside a lake at that lake's level (RiverReach.Fixed), and the pools come
    /// down to exactly it (RiverPoolPlanner). Those levels came with the built-in river data, from the 2′ grid's lakes, not
    /// from GLO-90's lake outlines (lakes-glo90-5.bin) the world draws. Of the 63,578 fixed stations inside an outline lake,
    /// 26,909 are more than 1.5 m off its level and 3,651 by 20 m or more (in 935 reaches), nearly all too high. Lake Como's
    /// stations are held at 274 m, the lake drawn at 197: at 1:25 the Adda left Como 4 blocks above it and stood above both
    /// Como and Lago di Garlate through Lecco, pouring into each.
    ///
    /// lake-course-levels-1.bin (in the mod; made with the EA-0148 probe's "bake-lake-course-levels" mode from the course list
    /// as BuildRivers gets it, EarthParams.RiverSourceAsBuilt, and lakes-glo90-5.bin): per station (by its position, which
    /// the flow file's reroutes keep) the level of the lake it belongs to: a fixed station's outline lake; a fixed station
    /// beyond every outline, of the same data lake (the same fixed level) as one inside it (the Adda through Lecco, held at
    /// Como's 274 m); an unfixed station inside an outline lake the data holds fixed stations in (between two of its fixed
    /// runs: Suldalsvatnet). <see cref="Apply"/> gives
    /// them the river level whose water top is the lake's (TerrainModel.RiverLevelOfLake), and, as RiverEnds does for the
    /// lakes of 1318, holds the river above a lake never below it and the river below it never above it.
    ///
    /// Layout: "EMLC", int32 version 1, int32 station count, int64 length and 32-byte SHA-256 of the lakes file it was made
    /// from, then a brotli block: per station float32 latitude, float32 longitude, int32 the lake's level (dm).
    /// </summary>
    public sealed class LakeCourseLevels
    {
        public const string FileName = "lake-course-levels-1.bin";
        public const int FileVersion = 1;
        /// <summary>The file this build reads (in the mod); any other is refused.</summary>
        public const long FileBytes = 291_300;
        public const string FileSha256 = "753e560c09dc47dded6b5ace248c8b56756037d0fe2feee73b67a5157b3fdc77";
        static readonly PinnedFile Pinned = new(FileName, FileBytes, FileSha256);
        /// <summary>The lake rules from which worlds read it (EarthParams.LakeRules).</summary>
        public const int Rules = 3;

        /// <summary>Whether these bytes are the pinned file (its size and SHA-256).</summary>
        public static bool IsExpected(byte[] bytes, out string why) => Pinned.Matches(bytes, out why);

        readonly Dictionary<(float, float), int> levels = new();
        /// <summary>Stations listed.</summary>
        public int Count => levels.Count;
        /// <summary>The lakes file it was made from (its length and SHA-256).</summary>
        public long LakesLength { get; private set; }
        public byte[] LakesSha256 { get; private set; }

        /// <summary>The level (m) of the lake the station at this position belongs to, or false.</summary>
        public bool TryGet(float lat, float lon, out double levelMetres)
        {
            bool found = levels.TryGetValue((lat, lon), out int dm);
            levelMetres = dm / 10.0;
            return found;
        }

        /// <summary>Every station listed: its position and its lake's level (m).</summary>
        public IEnumerable<(float Lat, float Lon, double LevelMetres)> Stations()
        {
            foreach (var kv in levels) yield return (kv.Key.Item1, kv.Key.Item2, kv.Value / 10.0);
        }

        public static LakeCourseLevels Read(byte[] file)
        {
            if (file.Length < 56 || file[0] != (byte)'E' || file[1] != (byte)'M' || file[2] != (byte)'L' || file[3] != (byte)'C')
                throw new InvalidDataException(FileName + ": not a lake course levels file");
            int version = BitConverter.ToInt32(file, 4);
            if (version != FileVersion) throw new InvalidDataException(FileName + ": version " + version + ", this build reads " + FileVersion);
            int n = BitConverter.ToInt32(file, 8);
            var d = new LakeCourseLevels { LakesLength = BitConverter.ToInt64(file, 12), LakesSha256 = file.AsSpan(20, 32).ToArray() };
            byte[] body = EarthBinary.UnbrotliAll(file, 52, FileName);
            if (body.Length != 12 * n) throw new InvalidDataException(FileName + ": " + body.Length + " bytes for " + n + " stations");
            for (int i = 0; i < n; i++)
                d.levels[(BitConverter.ToSingle(body, 12 * i), BitConverter.ToSingle(body, 12 * i + 4))] = BitConverter.ToInt32(body, 12 * i + 8);
            return d;
        }

        /// <summary>The file for these stations (position, the lake's level in dm), made from the lakes file
        /// <paramref name="lakesFile"/> (the bake).</summary>
        public static byte[] Write(IReadOnlyList<(float Lat, float Lon, int LevelDm)> stations, byte[] lakesFile)
        {
            var body = new byte[12 * stations.Count];
            for (int i = 0; i < stations.Count; i++)
            {
                BitConverter.TryWriteBytes(body.AsSpan(12 * i), stations[i].Lat);
                BitConverter.TryWriteBytes(body.AsSpan(12 * i + 4), stations[i].Lon);
                BitConverter.TryWriteBytes(body.AsSpan(12 * i + 8), stations[i].LevelDm);
            }
            using var ms = new MemoryStream();
            ms.Write("EMLC"u8);
            ms.Write(BitConverter.GetBytes(FileVersion));
            ms.Write(BitConverter.GetBytes(stations.Count));
            ms.Write(BitConverter.GetBytes((long)lakesFile.Length));
            ms.Write(System.Security.Cryptography.SHA256.HashData(lakesFile));
            using (var br = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.SmallestSize, true))
                br.Write(body);
            return ms.ToArray();
        }

        /// <summary>What Apply changed: the stations given a lake's level, how many of those it lowered and raised, the
        /// stations below a lake held down to it, above one held up to it, and above one brought from its old level to its new.</summary>
        public sealed class Result
        {
            public List<RiverReach> Reaches;
            public int Stations, Lowered, Raised, HeldBelow, HeldAbove, Flattened;
        }

        /// <summary>
        /// The courses with their lake stations at the levels of the lakes the world draws: each station this file lists (not
        /// the sea's) at <paramref name="riverLevelOfLake"/>(the lake's level), the whole metres whose river water top is the
        /// lake's. As RiverEnds holds the courses at the lakes of 1318: in a reach, the unfixed stations above its first lake
        /// station never below it and below its last never above it, and a reach never ends below where the reach it runs
        /// into starts. And the river above a lake that came down: its stations at the lake's old level, one after another up
        /// from it (the river data raised them to it), at its new. The reaches concerned are copied; the shared river data
        /// stays as it is.
        /// </summary>
        public Result Apply(List<RiverReach> source, Func<double, double> riverLevelOfLake)
        {
            var res = new Result { Reaches = source };
            if (source == null) return res;
            List<RiverReach> list = null;
            var changed = new bool[source.Count];
            RiverReach Own(int r)
            {
                list ??= new List<RiverReach>(source);
                if (!changed[r])
                {
                    var re = list[r];
                    list[r] = new RiverReach { Q = re.Q, Next = re.Next, Lon = re.Lon, Lat = re.Lat, Level = (short[])re.Level.Clone(),
                        Fixed = re.Fixed, Width = re.Width };
                    changed[r] = true;
                }
                return list[r];
            }
            for (int r = 0; r < source.Count; r++)
            {
                var re = source[r];
                if (re.Fixed == null || re.Lat == null) continue;
                int first = -1, last = -1;
                for (int k = 0; k < re.Lat.Length; k++)
                {
                    if (re.Fixed[k] && re.Level[k] == 0 || !TryGet(re.Lat[k], re.Lon[k], out double lake)) continue;
                    short level = (short)Math.Clamp(Math.Round(riverLevelOfLake(lake)), short.MinValue, short.MaxValue);
                    res.Stations++;
                    if (level < re.Level[k]) res.Lowered++;
                    else if (level > re.Level[k]) res.Raised++;
                    if (level != re.Level[k]) Own(r).Level[k] = level;
                    if (first < 0) first = k;
                    last = k;
                }
                if (first < 0) continue;
                var cur = list != null ? list[r] : re;
                short top = cur.Level[first], bottom = cur.Level[last];
                HoldAbove(r, first, re.Level[first], top);
                cur = list != null ? list[r] : re;
                for (int j = last + 1; j < re.Lat.Length; j++)
                    if (!re.Fixed[j] && cur.Level[j] > bottom) { Own(r).Level[j] = bottom; cur = list[r]; res.HeldBelow++; }
                // (the river's own stations between two lake stations keep their valley levels: the pools never rise to them)
            }
            if (list == null) return res;
            // the reaches above, downstream first: as the river above a lake in its own reach (HoldAbove), from where the reach
            // they run into starts, at its old level and its new
            for (int r = list.Count - 1; r >= 0; r--)
            {
                int nx = list[r].Next;
                if (nx < 0 || nx >= list.Count || !changed[nx] || list[r].Level == null || list[r].Lat == null) continue;
                HoldAbove(r, list[r].Lat.Length, source[nx].Level[0], list[nx].Level[0]);
            }
            res.Reaches = list;
            return res;

            // The river's own stations above station `end` of reach r (not a lake station: those keep their lake's level, a fixed
            // one of another lake its own), going up from it: those at the lake's old level `was`, one after another, come down
            // to its new level `now` (the river data raised the river above a lake to that lake's level, so a lake held too high
            // flattened the river above it to that height: the Mera above Lake Como at 274 m, the lake at 197); and none stays
            // below `now` (a river never runs up into a lake).
            void HoldAbove(int r, int end, short was, short now)
            {
                var re = list != null ? list[r] : source[r];
                bool flat = was != now;
                for (int j = end - 1; j >= 0; j--)
                {
                    if (re.Fixed != null && re.Fixed[j] || TryGet(re.Lat[j], re.Lon[j], out _)) { flat = false; continue; }
                    short l = re.Level[j];
                    if (flat && l == was) { if (l != now) { Own(r).Level[j] = now; re = list[r]; res.Flattened++; } continue; }
                    flat = false;
                    if (l < now) { Own(r).Level[j] = now; re = list[r]; res.HeldAbove++; }
                }
            }
        }
    }
}
