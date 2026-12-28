using System;
using System.Collections.Generic;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// sea-referee.bin (tools/water_overlays.py; Earth 0053 item 14, tall.14): release/1.0's water atlas (717fb18,
    /// tools/sea_referee.py) as its differences from the published terrain.bin, islands.bin and coasts.bin. Where GSHHG draws
    /// sea over what Copernicus GLO-90's water mask has as land at least 15 m high or under a glacier (Patagonia's fjords up
    /// to where the glaciers were decades ago, the Rakaia, Vanuatu's Maewo), that is land, and outlines GSHHG has shifted by
    /// 1–4 km nearby are opened as sea where the mask has ocean. Version 2 (tall.15, tools/sea_ocean.py) makes the
    /// coastline the mask's everywhere the two disagree by more than a shoreline offset: GSHHG land on the mask's ocean is
    /// sea (GLO-90 is 0 m there: lagoons, channels and fjord heads that were flat land at sea level), GSHHG sea on the mask's
    /// land is land (islands at their place, spits, reclaimed land). GSHHG land the mask has no land near (islands the mask
    /// lacks, such as Donousa and Silhouette; reefs GSHHG draws as islands) stays. Its changed coast tiles and islands are stored as
    /// stretches of the base outlines and new vertices (ReadPieces). Worlds with EarthParams.SeaReferee read the data as
    /// the referee left it (EarthData.SetSeaReferee); older worlds keep the files as they are.
    /// The file names its base files and the referee's results by the first 8 bytes of their SHA-256: it is applied only to
    /// the files it was made from, and data that already has the referee needs nothing.
    /// </summary>
    public sealed class SeaRefereeData
    {
        /// <summary>1: the referee (tall.14, never released); 2: with the mask's coastline (tall.15). The mod reads only its own.</summary>
        public const int FileVersion = 2;
        /// <summary>terrain.bin, islands.bin and coasts.bin: hashes of the files it applies to, and of the referee's.</summary>
        public readonly ulong[] Base = new ulong[3], Target = new ulong[3];
        readonly byte[] packed;
        readonly int gridWidth;
        bool loaded;
        readonly object loadLock = new object();

        /// <summary>The terrain grid cells the referee changed (as grid patches, applied before every other overlay).</summary>
        public IslandData.Patch[] TerrainPatches { get; private set; }
        HashSet<long> removedIslandCells;
        IslandData.Patch[] islandPatches;
        /// <summary>The refereed island list: an old island's index, or -1 with the island in newIslands.</summary>
        int[] islandSource;
        (float Area, float Height, float Width, Piece[] Outline)[] newIslands;
        Dictionary<int, CoastTile> coastTiles;

        SeaRefereeData(byte[] packed, int gridWidth) { this.packed = packed; this.gridWidth = gridWidth; }

        /// <summary>The first 8 bytes of a file's SHA-256 (EarthBinary.Sha8), how this file names its bases.</summary>
        public static ulong Hash(byte[] file) => EarthBinary.Sha8(file);

        /// <summary>Reads the header; the differences are unpacked on first use (Load).</summary>
        public static SeaRefereeData Read(Stream s, int gridWidth)
        {
            byte[] f = EarthBinary.ReadAll(s);
            EarthBinary.Expect(f, "EMSR", 60, "sea-referee.bin");
            if (BitConverter.ToInt32(f, 4) != FileVersion) throw new InvalidDataException("sea-referee.bin: version mismatch");
            if (BitConverter.ToInt32(f, 8) != gridWidth) throw new InvalidDataException("sea-referee.bin: layout mismatch");
            var d = new SeaRefereeData(f, gridWidth);
            for (int i = 0; i < 3; i++)
            {
                d.Base[i] = BitConverter.ToUInt64(f, 12 + 8 * i);
                d.Target[i] = BitConverter.ToUInt64(f, 36 + 8 * i);
            }
            return d;
        }

        public void Load()
        {
            lock (loadLock)
            {
                if (loaded) return;
                byte[] b = EarthBinary.UnbrotliAll(packed, 60, "sea-referee.bin");
                int o = 0;
                TerrainPatches = IslandData.ReadPatches(b, ref o, (int)EarthBinary.ReadVarint(b, ref o), gridWidth);
                int nRemoved = (int)EarthBinary.ReadVarint(b, ref o);
                removedIslandCells = new HashSet<long>();
                long cell = 0;
                for (int i = 0; i < nRemoved; i++) removedIslandCells.Add(cell += (long)EarthBinary.ReadVarint(b, ref o));
                islandPatches = IslandData.ReadPatches(b, ref o, (int)EarthBinary.ReadVarint(b, ref o), gridWidth);
                int nIslands = (int)EarthBinary.ReadVarint(b, ref o);
                islandSource = new int[nIslands];
                var inline = new List<(float Area, float Height, float Width, Piece[] Outline)>();
                int prev = -1;
                for (int i = 0; i < nIslands; i++)
                {
                    int tag = (int)EarthBinary.ReadVarint(b, ref o);
                    if (tag > 0) { islandSource[i] = prev += tag; continue; }
                    islandSource[i] = -1;
                    float area = BitConverter.ToSingle(b, o), height = BitConverter.ToSingle(b, o + 4), width = BitConverter.ToSingle(b, o + 8);
                    o += 12;
                    inline.Add((area, height, width, ReadPieces(b, ref o)));
                }
                newIslands = inline.ToArray();
                int nTiles = (int)EarthBinary.ReadVarint(b, ref o);
                coastTiles = new Dictionary<int, CoastTile>();
                int tile = 0;
                for (int i = 0; i < nTiles; i++)
                {
                    tile += (int)EarthBinary.ReadVarint(b, ref o);
                    var ct = new CoastTile { State = b[o++] };
                    if (ct.State != CoastData.NoData && (ct.State & CoastData.HasEdges) != 0)
                    {
                        ct.Runs = new Piece[(int)EarthBinary.ReadVarint(b, ref o)][];
                        for (int r = 0; r < ct.Runs.Length; r++) ct.Runs[r] = ReadPieces(b, ref o);
                    }
                    coastTiles[tile] = ct;
                }
                if (o != b.Length) throw new InvalidDataException("sea-referee.bin: trailing data");
                loaded = true;
            }
        }

        /// <summary>The islands and their grid patches as the referee left them.</summary>
        public IslandData ApplyTo(IslandData islands)
        {
            Load();
            var patches = new SortedDictionary<long, IslandData.Patch>();
            foreach (var p in islands.Patches)
            {
                long cell = (long)p.Row * gridWidth + p.Col;
                if (!removedIslandCells.Contains(cell)) patches[cell] = p;
            }
            foreach (var p in islandPatches) patches[(long)p.Row * gridWidth + p.Col] = p;
            var list = new IslandData.Island[islandSource.Length];
            int k = 0;
            for (int i = 0; i < list.Length; i++)
            {
                if (islandSource[i] >= 0) { list[i] = islands.Islands[islandSource[i]]; continue; }
                var (area, height, width, outline) = newIslands[k++];
                var isl = new IslandData.Island { AreaKm2 = area, Height = height, WidthKm = width };
                var lon = new List<double>();
                var lat = new List<double>();
                long qx = 0, qy = 0;
                foreach (var p in outline)
                {
                    if (p.Run < 0)
                    {
                        for (int m = 0; m < p.Count; m++)
                        {
                            qx += p.Dx[m];
                            qy += p.Dy[m];
                            lon.Add(qx * 1e-5);
                            lat.Add(qy * 1e-5);
                        }
                        continue;
                    }
                    var src = p.Run < islands.Islands.Length ? islands.Islands[p.Run] : null;
                    int end = p.Start + (p.Back ? 1 - p.Count : p.Count - 1);
                    if (src == null || p.Count < 1 || Math.Min(p.Start, end) < 0 || Math.Max(p.Start, end) >= src.Lon.Length)
                        throw new InvalidDataException("sea-referee.bin: an island copies outside the base islands");
                    for (int m = 0; m < p.Count; m++)
                    {
                        int j = p.Start + (p.Back ? -m : m);
                        lon.Add(src.Lon[j]);
                        lat.Add(src.Lat[j]);
                    }
                    // the base islands' vertices are whole 1e-5° steps
                    qx = (long)Math.Round(lon[lon.Count - 1] * 1e5);
                    qy = (long)Math.Round(lat[lat.Count - 1] * 1e5);
                }
                isl.Lon = lon.ToArray();
                isl.Lat = lat.ToArray();
                isl.MinLon = isl.MinLat = double.MaxValue;
                isl.MaxLon = isl.MaxLat = double.MinValue;
                for (int m = 0; m < isl.Lon.Length; m++)
                {
                    isl.MinLon = Math.Min(isl.MinLon, isl.Lon[m]);
                    isl.MaxLon = Math.Max(isl.MaxLon, isl.Lon[m]);
                    isl.MinLat = Math.Min(isl.MinLat, isl.Lat[m]);
                    isl.MaxLat = Math.Max(isl.MaxLat, isl.Lat[m]);
                }
                list[i] = isl;
            }
            var arr = new IslandData.Patch[patches.Count];
            patches.Values.CopyTo(arr, 0);
            return IslandData.Create(list, arr);
        }

        /// <summary>The coast outlines as the referee left them: each changed tile's runs put together from stretches of the
        /// base tile's runs and the vertices given.</summary>
        public CoastData ApplyTo(CoastData coasts)
        {
            Load();
            var tiles = new Dictionary<int, (byte, int[], int[], int[])>();
            foreach (var kv in coastTiles)
            {
                var ct = kv.Value;
                if (ct.Runs == null) { tiles[kv.Key] = (ct.State, null, null, null); continue; }
                int[] oRuns = Array.Empty<int>(), ox = Array.Empty<int>(), oy = Array.Empty<int>();
                byte old = coasts.State(kv.Key);
                if (old != CoastData.NoData && (old & CoastData.HasEdges) != 0) coasts.Decode(kv.Key, out oRuns, out ox, out oy);
                var first = new int[oRuns.Length];
                for (int r = 1; r < oRuns.Length; r++) first[r] = first[r - 1] + oRuns[r - 1];
                var runs = new int[ct.Runs.Length];
                var xs = new List<int>();
                var ys = new List<int>();
                for (int r = 0; r < ct.Runs.Length; r++)
                {
                    int before = xs.Count;
                    long px = 0, py = 0;
                    foreach (var p in ct.Runs[r])
                    {
                        if (p.Run < 0)
                        {
                            for (int m = 0; m < p.Count; m++)
                            {
                                px += p.Dx[m];
                                py += p.Dy[m];
                                xs.Add((int)px);
                                ys.Add((int)py);
                            }
                            continue;
                        }
                        int end = p.Start + (p.Back ? 1 - p.Count : p.Count - 1);
                        if (p.Run >= oRuns.Length || p.Count < 1 || Math.Min(p.Start, end) < 0 || Math.Max(p.Start, end) >= oRuns[p.Run])
                            throw new InvalidDataException("sea-referee.bin: coast tile " + kv.Key + " copies outside its base tile");
                        for (int m = 0; m < p.Count; m++)
                        {
                            int k = first[p.Run] + p.Start + (p.Back ? -m : m);
                            xs.Add(ox[k]);
                            ys.Add(oy[k]);
                        }
                        px = xs[xs.Count - 1];
                        py = ys[ys.Count - 1];
                    }
                    runs[r] = xs.Count - before;
                }
                tiles[kv.Key] = (ct.State, runs, xs.ToArray(), ys.ToArray());
            }
            return coasts.WithTiles(tiles);
        }

        /// <summary>A changed coast tile: its state and, when it has edges, its runs as pieces.</summary>
        sealed class CoastTile
        {
            public byte State;
            public Piece[][] Runs;
        }

        /// <summary>A stretch of base run Run (Count vertices from Start, backwards if Back), or with Run -1 Count vertices
        /// given as steps from the vertex before (the run's first from the tile's corner).</summary>
        struct Piece
        {
            public int Run, Start, Count;
            public bool Back;
            public int[] Dx, Dy;
        }

        /// <summary>A vertex list as pieces (tools/water_overlays.py encode_pieces): count, then per piece 0, n and n steps,
        /// or source+1, start and 2*length+backwards.</summary>
        static Piece[] ReadPieces(byte[] b, ref int o)
        {
            var pieces = new Piece[(int)EarthBinary.ReadVarint(b, ref o)];
            for (int q = 0; q < pieces.Length; q++)
            {
                int tag = (int)EarthBinary.ReadVarint(b, ref o);
                if (tag == 0)
                {
                    int n = (int)EarthBinary.ReadVarint(b, ref o);
                    var dx = new int[n];
                    var dy = new int[n];
                    for (int m = 0; m < n; m++)
                    {
                        dx[m] = (int)EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                        dy[m] = (int)EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    }
                    pieces[q] = new Piece { Run = -1, Count = n, Dx = dx, Dy = dy };
                }
                else
                {
                    int start = (int)EarthBinary.ReadVarint(b, ref o), len = (int)EarthBinary.ReadVarint(b, ref o);
                    pieces[q] = new Piece { Run = tag - 1, Start = start, Count = len >> 1, Back = (len & 1) != 0 };
                }
            }
            return pieces;
        }
    }
}
