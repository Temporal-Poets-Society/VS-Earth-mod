using System;
using System.Collections.Generic;
using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// lakes-glo90-1.bin (tools/bake_lake_outlines.py; 0053 item 17, proposed): the lakes of the Copernicus GLO-90 water body
    /// mask north of 60°S as outlines, each with its level (the median GLO-90 height of its largest piece) and flags, in 1°
    /// tiles. Left out: lakes Earth's sea has, reservoirs, lakes on glaciers, and the lakes on Earth's own salt and terminal
    /// lakes (the grid keeps those at their 1318 extent). Each tile holds its own pieces of the lakes, cut at the tile's
    /// edges: rings are closed, and an edge with both ends on the same side of the tile is that cut, not a shore. About 58 MB,
    /// too large for the mod's zip: it comes with the GLO-90 heights (EarthElevationSystem).
    /// </summary>
    public sealed class LakeOutlineData
    {
        public const int Works1318LakeRules = 6, Works1318PointRules = 5;
        /// <summary>The newest version this build reads. 2 (decision 0069 rule 9): the same rules with Global Dam Watch's
        /// reservoirs left out too (tools/reservoir_list.py; the Seimare Dam's reservoir of 2013 among them). 3 (EA-0147):
        /// version 2's lakes, levels and flags, each tile outlined with its neighbours' facing mask cells
        /// (tools/recontour_lake_outlines.py), so a lake's pieces meet where its shore crosses a tile's edge: version 2 drew
        /// each tile alone, and its pieces stepped by a whole mask cell, or were notched by half of one, along every whole
        /// degree a lake crosses (straight seams on World Map's chart along 27°E at 1:10). 4 (decision 0090, EA-0150):
        /// version 3's lakes cut into their water bodies, each at its own level (tools/relevel_lake_outlines.py): the bake
        /// joined everything the mask connects into one lake at its largest piece's level, so a reservoir or a lake the mask
        /// joins to a bigger one at another level was drawn metres above or below its own water (the Pielisjoki's Kuurna
        /// reservoir at Pielinen's level, 10 m up, held by rims with the river in a trench below; Cross Lake at Lake
        /// Winnipeg's), and the reservoirs among them now left out. 5 (decision 0092, EA-0148): version 4's lakes, levels and
        /// flags on GLO-90's own grid: the mask is pixel-is-point (cell (r, c) centred on (lat0 + 1 - r/1200, lon0 + c/cols),
        /// as FineElevation reads the heights), and versions 1-4 drew each cell half a cell south and east of that, so every
        /// shore lay 4.6 blocks south and 4.6-14 east of the heights' flat water at 1:10. Units 4,800 a degree (half a cell
        /// a whole number at every column count); each tile outlined with its neighbours' cells and clipped to it
        /// (tools/recontour_lake_outlines.py, tools/relevel_lake_outlines.py).</summary>
        public const int FileVersion = 5;
        /// <summary>Version 1's file name in the GLO-90 folder and on Earth's data release; a new version gets a new name.</summary>
        public const string FileName = "lakes-glo90-1.bin";
        /// <summary>The version 1 file this build reads (from the bake of 7 November 2026); any other is refused.</summary>
        public const long FileBytes = 58_106_553;
        public const string FileSha256 = "8f0075ac42d15589682333a500a20a63bfb7bdacfceec9ea52ad2d9979236384";
        /// <summary>Version 2's file (the bake of 12 November 2026).</summary>
        public const string FileName2 = "lakes-glo90-2.bin";
        public const long FileBytes2 = 57_734_593;
        public const string FileSha2562 = "51e2a4b63a6a42343a50c77a5bc9a15dfda1f7e97d5e3e96cadf17ed130f53d6";
        /// <summary>Version 3's file (EA-0147, re-contoured from version 2 on 16 November 2026).</summary>
        public const string FileName3 = "lakes-glo90-3.bin";
        public const long FileBytes3 = 57_742_609;
        public const string FileSha2563 = "ea3d4cd1b690192fe9613cf9ccafbf4bc4f15413bcb68b88b9bac3ffa18d163c";
        /// <summary>Version 4's file (EA-0150, version 3 cut into water bodies on 16 November 2026).</summary>
        public const string FileName4 = "lakes-glo90-4.bin";
        public const long FileBytes4 = 56_791_888;
        public const string FileSha2564 = "269f85a763de2b3c443657f18f7bbbc5a01939462bef08a584ec2372d87c9795";
        /// <summary>Version 5's file (EA-0148, version 4 on GLO-90's pixel-is-point grid, 17 November 2026).</summary>
        public const string FileName5 = "lakes-glo90-5.bin";
        public const long FileBytes5 = 57_108_482;
        public const string FileSha2565 = "d877a5393b3862eb3767e57cfefb33ec59850ab323acbfde00ad77b7e39722e0";
        static readonly PinnedFile[] Pins = { new(FileName, FileBytes, FileSha256),
            new(FileName2, FileBytes2, FileSha2562),
            new(FileName3, FileBytes3, FileSha2563),
            new(FileName4, FileBytes4, FileSha2564),
            new(FileName5, FileBytes5, FileSha2565) };
        static PinnedFile Pin(int version) => Pins[Math.Clamp(version, 1, FileVersion) - 1];
        public static string FileNameFor(int version) => Pin(version).Name;
        public static long FileBytesFor(int version) => Pin(version).Bytes;
        public static string FileSha256For(int version) => Pin(version).Sha256;
        /// <summary>Whether these bytes are this version's file this build reads (size and SHA-256).</summary>
        public static bool IsExpected(int version, byte[] bytes, out string why) => Pin(version).Matches(bytes, out why);
        /// <summary>Whether a file made for a lake outlines file (its recorded length and SHA-256) was made for this version's.</summary>
        public static bool MadeFor(int version, long length, byte[] sha256) => length == Pin(version).Bytes && PinnedFile.HashIs(sha256, Pin(version).Sha256);
        /// <summary>The works file in the mod (earthdata; Works1318Data), file version 3: version 2's areas byte for byte and in
        /// their order, then works rules 4's with Works1318Data.Late. works-1318.bin (versions 1 and 2) is gone: this one serves
        /// every world, each skipping what its rules lack (Works1318Data.SkipFor). A later bake that moves areas a saved world
        /// has needs a new version and name again.</summary>
        public const string WorksFileName = "works-1318-2.bin";
        /// <summary>Works rules 5's file (file version 4).</summary>
        public const string WorksFileName3 = "works-1318-3.bin";
        /// <summary>Works rules 6's file (file version 5, tools/bake_lakes_1318.py): works-1318-3.bin's areas byte for byte and
        /// in their order in every tile, then the lakes of 1318 and the LAND of the Salton Sea.</summary>
        public const string WorksFileName4 = "works-1318-4.bin";
        public const string WorksMagic = "EMWK";
        public const byte NoData = 255, NoLakes = 0, HasLakes = 1;
        public const byte FlagSalt = 1, FlagRaised = 2, FlagMissing = 4;
        /// <summary>From version 3: river water under three mask pixels across. Channel rules 1 omit these pieces where
        /// courses draw streams down to 20 m³/s. Wide water has no flags.</summary>
        public const byte FlagNarrow = 16;

        const int HeaderBytes = 24;

        /// <summary>The file's version (its header's).</summary>
        public int Version { get; private set; }
        /// <summary>Vertex units per degree, tile size (degrees), tiles across and down.</summary>
        public int Unit { get; private set; }
        public int TileDeg { get; private set; }
        public int TilesX { get; private set; }
        public int TilesY { get; private set; }
        byte[] file, states;
        int[] offset, length;
        /// <summary>The file's name in error messages.</summary>
        string name;

        /// <summary>Whether these bytes are the file this build was made for (size and SHA-256).</summary>
        public static bool IsExpected(byte[] bytes, out string why) => Pins[0].Matches(bytes, out why);

        /// <summary>A lake outlines file of version 1 to <see cref="FileVersion"/>, by its header.</summary>
        public static LakeOutlineData Read(byte[] file)
        {
            int v = file != null && file.Length >= 8 ? BitConverter.ToInt32(file, 4) : 0;
            return Read(file, FileNameFor(v), "EMLO", v is >= 1 and <= FileVersion ? v : FileVersion);
        }

        /// <summary>A works file: version 1 (step 1, the Netherlands), 2 (and the canals'), 3 (and works rules 4's), 4 or 5,
        /// by its header.</summary>
        public static LakeOutlineData ReadWorks(byte[] file)
        {
            int v = file != null && file.Length >= 8 ? BitConverter.ToInt32(file, 4) : 0;
            return Read(file, v >= 5 ? WorksFileName4 : v >= 4 ? WorksFileName3 : WorksFileName, WorksMagic, v is >= 1 and <= 5 ? v : 5);
        }

        /// <summary>A file of this layout (also RiverOutlineData's, with its own magic).</summary>
        internal static LakeOutlineData Read(byte[] file, string name, string magic, int version)
        {
            EarthBinary.Expect(file, magic, HeaderBytes, name);
            if (BitConverter.ToInt32(file, 4) != version) throw new InvalidDataException(name + ": version mismatch");
            var d = new LakeOutlineData
            {
                file = file, name = name, Version = version, Unit = BitConverter.ToInt32(file, 8), TileDeg = BitConverter.ToInt32(file, 12),
                TilesX = BitConverter.ToInt32(file, 16), TilesY = BitConverter.ToInt32(file, 20),
            };
            if (d.Unit <= 0 || d.TileDeg <= 0 || d.TilesX * d.TileDeg != 360 || d.TilesY * d.TileDeg != 180) throw new InvalidDataException(name + ": layout mismatch");
            int n = d.TilesX * d.TilesY;
            if (file.Length < HeaderBytes + n) throw new InvalidDataException(name + ": cut short");
            d.states = new byte[n];
            Buffer.BlockCopy(file, HeaderBytes, d.states, 0, n);
            d.offset = new int[n];
            d.length = new int[n];
            int o = HeaderBytes + n;
            for (int t = 0; t < n; t++)
            {
                if (d.states[t] != HasLakes) continue;
                if (o + 8 > file.Length) throw new InvalidDataException(name + ": cut short");
                d.offset[t] = BitConverter.ToInt32(file, o);
                d.length[t] = BitConverter.ToInt32(file, o + 4);
                if (d.offset[t] < 0 || d.length[t] <= 0 || (long)d.offset[t] + d.length[t] > file.Length) throw new InvalidDataException(name + ": bad tile index");
                o += 8;
            }
            return d;
        }

        /// <summary>The tile holding a point (row 0 at 90°S), or -1 outside the grid, and the point's offset (degrees) from the
        /// tile's south-west corner (as CoastData.TileAt).</summary>
        public int TileAt(double lat, double lon, out double dLat, out double dLon)
        {
            double u = Geo.Wrap180(lon) + 180, v = lat + 90;
            int c = Math.Clamp((int)Math.Floor(u / TileDeg), 0, TilesX - 1), r = (int)Math.Floor(v / TileDeg);
            dLon = Math.Max(0, u - c * TileDeg);
            dLat = Math.Max(0, v - r * TileDeg);
            return r < 0 || r >= TilesY ? -1 : r * TilesX + c;
        }

        public byte State(int tile) => tile < 0 || tile >= states.Length ? NoData : states[tile];

        /// <summary>
        /// A tile with lakes: each lake's level (m) and flags, and its rings (lake, vertex count), with their vertices in
        /// units from the tile's south-west corner.
        /// </summary>
        public void Decode(int tile, out float[] level, out byte[] flags, out int[] ringLake, out int[] ringLength, out int[] vx, out int[] vy)
        {
            byte[] b = EarthBinary.UnbrotliAll(file, offset[tile], length[tile], name + ": tile " + tile);
            int o = 0;
            int lakes = (int)EarthBinary.ReadVarint(b, ref o);
            level = new float[lakes];
            flags = new byte[lakes];
            var rl = new List<int>();
            var rn = new List<int>();
            var xs = new List<int>();
            var ys = new List<int>();
            for (int k = 0; k < lakes; k++)
            {
                level[k] = EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o)) / 10f;
                flags[k] = (byte)EarthBinary.ReadVarint(b, ref o);
                int rings = (int)EarthBinary.ReadVarint(b, ref o);
                long x = 0, y = 0;
                for (int r = 0; r < rings; r++)
                {
                    int n = (int)EarthBinary.ReadVarint(b, ref o);
                    rl.Add(k);
                    rn.Add(n);
                    for (int j = 0; j < n; j++)
                    {
                        x += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                        y += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                        xs.Add((int)x);
                        ys.Add((int)y);
                    }
                }
            }
            ringLake = rl.ToArray();
            ringLength = rn.ToArray();
            vx = xs.ToArray();
            vy = ys.ToArray();
        }
    }
}
