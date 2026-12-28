using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EarthMap.Core
{
    public sealed class RoadData
    {
        public const string Magic = "EMRD";
        public const int FormatVersion = 2;
        const int HeaderBytes = 52;

        // Match the baker's header positions and density encoding.
        const int VersionOffset = 4, UnitsOffset = 8, WestOffset = 12, SouthOffset = 16, ColsOffset = 20, RowsOffset = 24,
            RoadCountOffset = 28, NodeCountOffset = 32, StringCountOffset = 36, StringsLengthOffset = 40, NodesLengthOffset = 44, RoadsLengthOffset = 48;
        const int MinFormatVersion = 1, DensityFormatVersion = 2, MaxCols = 360, MaxRows = 180, MinDensityLevels = 1, MaxDensityLevels = 32,
            DensityCountBytes = 4, DensityLevelBytes = 4, TileIndexEntryBytes = 8;

        public static readonly string[] States =
        {
            "in use in 1318", "probably in use in 1318", "probably a path by 1318", "route recorded before 1318",
            "minor route recorded before 1318", "road known, course not located", "out of use before 1318", "first used after 1318",
            "waterway, ferry, portage or winter road", "long-distance route travelled 1325-54", "modelled path",
        };
        public const int StateOutOfUse = 6, StateLater = 7;

        public static readonly string[] Kinds = { "built road", "earth road", "track or trail", "water", "course not recorded", "modelled trail" };
        public const int KindBuilt = 0, KindEarth = 1, KindTrack = 2, KindWater = 3, KindNotRecorded = 4, KindModelled = 5;

        public static readonly string[] Ranks = { "main", "secondary", "local" };

        public static readonly string[] CrossingKinds = { "bridge", "ferry", "crossing place", "ford", "a recorded road's crossing" };
        public const byte CrossingUnknown = 255;

        public readonly struct Node
        {
            public readonly double Lon, Lat;
            public readonly string Name;
            public readonly bool Junction;
            public Node(double lon, double lat, string name, bool junction) { Lon = lon; Lat = lat; Name = name; Junction = junction; }
        }

        public sealed class Road
        {
            public byte State, Kind, Rank, Use;
            public string Source, Name;
        }

        public readonly struct Crossing
        {
            /// <summary>Index of the piece's vertex on the river.</summary>
            public readonly int Vertex;
            public readonly byte Kind;
            /// <summary>River flow in m³/s.</summary>
            public readonly int Flow;
            public Crossing(int vertex, byte kind, int flow) { Vertex = vertex; Kind = kind; Flow = flow; }
        }

        /// <summary>A road's course within one tile.</summary>
        public sealed class Piece
        {
            public int Road;
            /// <summary>Endpoint node indices; -1 for no node.</summary>
            public int StartNode, EndNode;
            public double[] Lon, Lat;
            public Crossing[] Crossings;
            /// <summary>Density bitmask per segment; null for format 1.</summary>
            public uint[] Keep;
        }

        /// <summary>Spacing units in metres, finest first; empty for format 1.</summary>
        public float[] Levels { get; private set; } = Array.Empty<float>();

        /// <summary>Nearest spacing level on a log scale; -1 when the file has no levels.</summary>
        public int LevelFor(double unitMetres)
        {
            if (Levels.Length == 0 || !(unitMetres > 0)) return -1;
            int best = 0;
            for (int k = 1; k < Levels.Length; k++)
                if (Math.Abs(Math.Log(Levels[k] / unitMetres)) < Math.Abs(Math.Log(Levels[best] / unitMetres))) best = k;
            return best;
        }

        public static bool Kept(Piece p, int segment, int level) =>
            level < 0 || p.Keep == null || segment < 0 || segment >= p.Keep.Length || (p.Keep[segment] >> level & 1) != 0;

        public static readonly PinnedFile[] Files =
        {
            new("roads-1318-alps-13.bin", 39_684, "08d5bb48394fa5cdcb4b42cc304325c3124ed725665cdc00ed7fec9d894a8468"),
            new("roads-1318-alps-14.bin", 40_856, "51096842f430591cadbda016185acafda1959eafec468505783af91b6411afe5"),
            new("roads-1318-europe-2.bin", 3_815_777, "d0fbf10ec48b9c6c2a8356a92d1dc69c49714e443a79fd81701f545e7167c248"),
            new("roads-1318-europe-3.bin", 3_844_610, "2dca3fe4fa8122641c1b91ab51c2bcfa758676fceaa29a7249cc2f910f820647"),
            new("roads-1318-europe-7.bin", 15_735_815, "497ec0cc6dcba30737e602271c3ccfcf638f47205ec8e1684ac598b290776620"),
            new("roads-1318-europe-11.bin", 2_839_425, "9b18ed23841d83609c186768437349bad96d5986c75c291043c8dcb3eb9bf0ff"),
            new("roads-1318-europe-13.bin", 1_458_613, "bf34ce352832e25bab32779c505aa9824565d11b1a4cc4e4fd44a3d72f633eef"),
            new("roads-1318-europe-15.bin", 1_136_930, "3796ae2f236234cec7e12f81f5463fccce345c88735c8abd04e5fb027859147d"),
            new("roads-1318-europe-17.bin", 1_132_282, "07fc4edc40a9895c856137731c4fcf122676c28c425d85f3500ec87fe0c573a6"),
            new("roads-1318-europe-21.bin", 1_166_662, "20248bb137ec3c576b0cc12eb84f331ea5fcced8a3a2828223931629c17af53c"),
            new("roads-1318-world-3.bin", 1_934_705, "b061f910a854cff15c8f173b20b34da5cc12e07aac15a7c0ca03e877aa176b37"),
            new("roads-1318-world-9.bin", 2_127_620, "1a02deb6dd690f60c0a283f8a7724302a3cc37f9c483099dff3861285e19dcdd"),
            new("roads-1318-world-19.bin", 2_398_261, "f244eb660eb8b2f1366c48d497b6883165cfb0dd2e5acc2857d42ecf1648de9c"),
            new("roads-1318-world-21.bin", 2_398_261, "a88e646e83b692d71d24b1d6357446ba8d3dfd2986aeac12ecda524cc6e0ca96"),
            new("roads-1318-world-23.bin", 2_444_170, "0e16dbe38d7ed0adc79841ce393761fa1fcd5517f30fcf79ce94238d8a936559"),
        };
        public static PinnedFile Newest => Files[^1];

        public static RoadData Load(string earthFolder, string fileName)
        {
            var f = Array.Find(Files, x => x.Name == fileName) ?? throw new InvalidDataException("this Earth doesn't know the road file " + fileName);
            string path = EarthDataStore.PathOf(earthFolder, f.Name);
            if (!System.IO.File.Exists(path)) throw new FileNotFoundException("the road file " + f.Name + " is not in " + EarthDataStore.Folder(earthFolder) + " (copy it there from the Earth Data Atlas's bake)", path);
            byte[] bytes = System.IO.File.ReadAllBytes(path);
            if (!f.Matches(bytes))
                throw new InvalidDataException(path + " is not the road file this Earth pins (" + f.Bytes + " bytes, SHA-256 " + f.Sha256 + ")");
            return Read(bytes, f.Name);
        }

        // Coordinate units per degree; grid origin and dimensions are in whole degrees.
        public readonly int Units, West, South, Cols, Rows;
        public readonly string[] Strings;
        public readonly Node[] Nodes;
        public readonly Road[] Roads;
        readonly byte[] file;
        readonly string name;
        readonly int version;
        readonly int[] tileOffset, tileLength;

        RoadData(byte[] file, string name)
        {
            this.file = file;
            this.name = name;
            EarthBinary.Expect(file, Magic, HeaderBytes, name);
            int Int(int at) => BitConverter.ToInt32(file, at);
            version = Int(VersionOffset);
            if (version < MinFormatVersion || version > FormatVersion) throw new InvalidDataException(name + ": version " + version + ", this Earth reads versions 1 to " + FormatVersion);
            Units = Int(UnitsOffset); West = Int(WestOffset); South = Int(SouthOffset); Cols = Int(ColsOffset); Rows = Int(RowsOffset);
            int roads = Int(RoadCountOffset), nodes = Int(NodeCountOffset), strings = Int(StringCountOffset), lenS = Int(StringsLengthOffset), lenN = Int(NodesLengthOffset), lenR = Int(RoadsLengthOffset);
            if (Units <= 0 || Cols <= 0 || Rows <= 0 || Cols > MaxCols || Rows > MaxRows || roads < 0 || nodes < 0 || strings < 0 || lenS < 0 || lenN < 0 || lenR < 0)
                throw new InvalidDataException(name + ": bad header");
            int index = HeaderBytes;
            if (version >= DensityFormatVersion)
            {
                int levels = Int(HeaderBytes);
                if (levels < MinDensityLevels || levels > MaxDensityLevels || file.Length < HeaderBytes + DensityCountBytes + DensityLevelBytes * levels) throw new InvalidDataException(name + ": bad density levels");
                var l = new float[levels];
                for (int k = 0; k < levels; k++)
                {
                    l[k] = BitConverter.ToSingle(file, HeaderBytes + DensityCountBytes + DensityLevelBytes * k);
                    if (!(l[k] > 0) || k > 0 && l[k] <= l[k - 1]) throw new InvalidDataException(name + ": density levels not rising");
                }
                Levels = l;
                index += DensityCountBytes + DensityLevelBytes * levels;
            }
            EarthBinary.TileIndex(file, index, Cols * Rows, name, out tileOffset, out tileLength);
            int at = index + TileIndexEntryBytes * Cols * Rows;
            Strings = ReadStrings(EarthBinary.UnbrotliAll(file, at, lenS, name + " strings"), strings);
            at += lenS;
            Nodes = ReadNodes(EarthBinary.UnbrotliAll(file, at, lenN, name + " nodes"), nodes);
            at += lenN;
            Roads = ReadRoads(EarthBinary.UnbrotliAll(file, at, lenR, name + " roads"), roads);
        }

        public static RoadData Read(byte[] file, string name)
        {
            try { return new RoadData(file, name); }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or DecoderFallbackException or OverflowException)
            {
                throw new InvalidDataException(name + ": damaged (" + e.Message + ")", e);
            }
        }

        string[] ReadStrings(byte[] b, int count)
        {
            var s = new string[count];
            int o = 0;
            for (int i = 0; i < count; i++)
            {
                int n = checked((int)EarthBinary.ReadVarint(b, ref o));
                s[i] = Encoding.UTF8.GetString(b, o, n);
                o += n;
            }
            return s;
        }

        string StringOr(ulong plusOne) => plusOne == 0 ? "" : plusOne <= (ulong)Strings.Length ? Strings[plusOne - 1]
            : throw new InvalidDataException(name + ": a name outside its strings");

        Node[] ReadNodes(byte[] b, int count)
        {
            var n = new Node[count];
            int o = 0;
            long x = 0, y = 0;
            for (int i = 0; i < count; i++)
            {
                x += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                y += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                string nm = StringOr(EarthBinary.ReadVarint(b, ref o));
                n[i] = new Node((double)x / Units, (double)y / Units, nm, b[o++] == 0);
            }
            return n;
        }

        Road[] ReadRoads(byte[] b, int count)
        {
            var r = new Road[count];
            int o = 0;
            for (int i = 0; i < count; i++)
            {
                var road = new Road { State = b[o], Kind = b[o + 1], Rank = b[o + 2], Use = b[o + 3] };
                o += 4;
                ulong source = EarthBinary.ReadVarint(b, ref o);
                road.Source = StringOr(source + 1);
                road.Name = StringOr(EarthBinary.ReadVarint(b, ref o));
                if (road.State >= States.Length || road.Kind >= Kinds.Length || road.Rank >= Ranks.Length)
                    throw new InvalidDataException(name + ": road " + i + " has a state, kind or rank this Earth doesn't know");
                r[i] = road;
            }
            return r;
        }

        public bool HasTile(int col, int row) => col >= 0 && row >= 0 && col < Cols && row < Rows && tileLength[row * Cols + col] > 0;

        /// <summary>Tile index for its south-west corner in whole degrees; -1 outside the grid.</summary>
        public int TileAt(int lon, int lat)
        {
            int col = lon - West, row = lat - South;
            return col < 0 || row < 0 || col >= Cols || row >= Rows ? -1 : row * Cols + col;
        }

        /// <summary>Tiles under the block box from (x0, z0) to (x1, z1), x1 at or east of x0, grown by pad degrees, latitude
        /// first. The longitudes run east from the box's west edge, over the antimeridian or the ring's end where the box
        /// crosses them, and are all of them for a box as wide as the Earth: a box's width, not its longitudes' spread, tells
        /// a wide box from one across the seam (EA-0262). With skipGutter, nothing for a box within the gutter.</summary>
        internal static IEnumerable<int> TilesIn(RoadData data, EarthGeometry geo, double x0, double z0, double x1, double z1, int pad, bool skipGutter)
        {
            var a = geo.ToGeo(x0, z0);
            var b = geo.ToGeo(x1, z1);
            bool crosses = geo.Wraps && x1 - x0 < geo.RingLength
                && EarthGeometry.WrapRingOffset(x1 - geo.RingStart, geo.RingLength) < EarthGeometry.WrapRingOffset(x0 - geo.RingStart, geo.RingLength);
            // both corners in the gutter: the box lies in it, unless it spans the Earth from one gutter to the other
            if (skipGutter && a.InGutter && b.InGutter && (a.U == b.U || crosses)) yield break;
            bool whole = geo.Wraps && x1 - x0 >= geo.RingLength || (crosses ? 1 - a.U + b.U : b.U - a.U) >= 1;
            int lonW = (int)Math.Floor(a.Lon) - pad, lonE = (int)Math.Floor(b.Lon) + (b.Lon < a.Lon ? 360 : 0) + pad;
            if (whole || lonE - lonW >= 360) lonE = lonW + 359;
            int latS = (int)Math.Floor(Math.Min(a.Lat, b.Lat)) - pad, latN = (int)Math.Floor(Math.Max(a.Lat, b.Lat)) + pad;
            for (int lat = latS; lat <= latN; lat++)
                for (int lonRaw = lonW; lonRaw <= lonE; lonRaw++)
                {
                    int tile = data.TileAt((lonRaw % 360 + 360 + 180) % 360 - 180, lat);
                    if (tile >= 0) yield return tile;
                }
        }

        /// <summary>Pieces at tile index row * Cols + col; empty for a tile without roads.</summary>
        public Piece[] Tile(int tile)
        {
            if (tile < 0 || tile >= tileLength.Length || tileLength[tile] == 0) return Array.Empty<Piece>();
            try { return ReadTile(tile); }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException)
            {
                throw new InvalidDataException(name + ": tile " + tile + " damaged (" + e.Message + ")", e);
            }
        }

        Piece[] ReadTile(int tile)
        {
            byte[] b = EarthBinary.UnbrotliAll(file, tileOffset[tile], tileLength[tile], name + " tile " + tile);
            long x0 = (long)(West + tile % Cols) * Units, y0 = (long)(South + tile / Cols) * Units;
            int o = 0;
            var pieces = new Piece[checked((int)EarthBinary.ReadVarint(b, ref o))];
            for (int i = 0; i < pieces.Length; i++)
            {
                var p = new Piece { Road = checked((int)EarthBinary.ReadVarint(b, ref o)) };
                p.StartNode = checked((int)EarthBinary.ReadVarint(b, ref o)) - 1;
                p.EndNode = checked((int)EarthBinary.ReadVarint(b, ref o)) - 1;
                if (p.Road >= Roads.Length || p.StartNode >= Nodes.Length || p.EndNode >= Nodes.Length)
                    throw new InvalidDataException(name + ": tile " + tile + " names a road or node the file lacks");
                int n = checked((int)EarthBinary.ReadVarint(b, ref o));
                if (n < 2 || n > b.Length) throw new InvalidDataException(name + ": tile " + tile + " has a piece of " + n + " vertices");
                p.Lon = new double[n];
                p.Lat = new double[n];
                long x = 0, y = 0;
                for (int k = 0; k < n; k++)
                {
                    x += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    y += EarthBinary.UnZigzag(EarthBinary.ReadVarint(b, ref o));
                    p.Lon[k] = (double)(x0 + x) / Units;
                    p.Lat[k] = (double)(y0 + y) / Units;
                }
                p.Crossings = new Crossing[checked((int)EarthBinary.ReadVarint(b, ref o))];
                for (int c = 0; c < p.Crossings.Length; c++)
                {
                    int vertex = checked((int)EarthBinary.ReadVarint(b, ref o));
                    byte kind = b[o++];
                    int flow = checked((int)EarthBinary.ReadVarint(b, ref o));
                    if (vertex >= n || kind >= CrossingKinds.Length && kind != CrossingUnknown)
                        throw new InvalidDataException(name + ": tile " + tile + " has a crossing off its piece or of an unknown kind");
                    p.Crossings[c] = new Crossing(vertex, kind, flow);
                }
                if (version >= DensityFormatVersion)
                {
                    p.Keep = new uint[n - 1];
                    int runs = checked((int)EarthBinary.ReadVarint(b, ref o)), at = 0;
                    for (int r = 0; r < runs; r++)
                    {
                        int count = checked((int)EarthBinary.ReadVarint(b, ref o));
                        uint mask = checked((uint)EarthBinary.ReadVarint(b, ref o));
                        if (count < 1 || at + count > n - 1) throw new InvalidDataException(name + ": tile " + tile + " has density levels past its piece's segments");
                        for (int s = 0; s < count; s++) p.Keep[at++] = mask;
                    }
                    if (at != n - 1) throw new InvalidDataException(name + ": tile " + tile + " has density levels for " + at + " of " + (n - 1) + " segments");
                }
                pieces[i] = p;
            }
            if (o != b.Length) throw new InvalidDataException(name + ": tile " + tile + " has " + (b.Length - o) + " bytes after its pieces");
            return pieces;
        }
    }
}
