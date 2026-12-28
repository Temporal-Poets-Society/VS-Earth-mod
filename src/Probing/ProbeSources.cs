using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthMap.Core;

namespace EarthMap.Probing
{
    public sealed class ProbeSources : EarthModelBuilder.IGlo90Sources, EarthModelBuilder.IEcologySources
    {
        public string ModRoot { get; }
        public string Store { get; }
        public List<EarthModelBuilder.Glo90Layer> Layers { get; } = new();

        public IReadOnlyCollection<string> Hidden { get; init; } = Array.Empty<string>();

        public IReadOnlyCollection<string> Damaged { get; init; } = Array.Empty<string>();

        public string TileFolder { get; init; }

        readonly ConcurrentDictionary<string, string> read = new(StringComparer.Ordinal);
        readonly ConcurrentQueue<string> failures = new();
        EarthData data;

        public ProbeSources(string modRoot, string store)
        {
            ModRoot = modRoot ?? throw new ArgumentNullException(nameof(modRoot));
            if (!Directory.Exists(ModRoot)) throw new ProbeDataMissing("the mod folder " + ModRoot + " is not there (an unpacked Earth zip or the build's mod folder)");
            Store = store;
        }

        public TerrainModel Build(EarthParams p)
        {
            var dams = p.DamRules >= 1 && p.FineElevation >= 1 ? Dams(p) : null;
            var flow = p.FlowRules >= 1 && p.FineElevation >= 1 ? Flow(p) : null;
            var model = p.BuildModel(Data, dams, null, flow);
            EarthModelBuilder.Glo90(model, p, dams, flow, this);
            EarthModelBuilder.Ecology(model, p, this);
            if (p.RoadRules >= 1)
            {
                var (rules, data) = Roads(p);
                EarthModelBuilder.RoadMeadows(model, EarthModelBuilder.RoadLayout(p, model, new RoadRules(rules, p.RoadRules), data).courses);
            }
            EarthModelBuilder.Seal(model, null);
            return model;
        }

        /// <summary>Files read as (relative path, SHA-256), ordered ordinally by path.</summary>
        public IReadOnlyList<(string Path, string Sha256)> Read => read.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => (k.Key, k.Value)).ToList();

        public IReadOnlyCollection<string> Failures => failures;

        ProbeDataMissing Fail(string why)
        {
            failures.Enqueue(why);
            return new ProbeDataMissing(why);
        }

        byte[] File(string rel, string path)
        {
            if (Hidden.Contains(rel) || !System.IO.File.Exists(path)) throw Fail(rel + " is missing (" + path + ")");
            byte[] bytes;
            try { bytes = System.IO.File.ReadAllBytes(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Fail(rel + " could not be read: " + e.Message); }
            if (Damaged.Contains(rel)) bytes = bytes.AsSpan(0, bytes.Length / 2).ToArray();
            read[rel] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            return bytes;
        }

        string StoreRoot(string what) => Store ?? throw Fail(what + " is in the data store and no store was given");

        byte[] StoreData(string name, PinnedFile[] pinned)
        {
            var f = Array.Find(pinned, x => x.Name == name) ?? throw Fail("data/" + name + " is not a file of this build's data store");
            string rel = "store/" + EarthDataStore.Subfolder + "/" + name;
            byte[] b = File(rel, EarthDataStore.PathOf(StoreRoot(rel), name));
            if (b.LongLength != f.Bytes || !string.Equals(read[rel], f.Sha256, StringComparison.OrdinalIgnoreCase))
                throw Fail(rel + " is not the release's (" + b.LongLength + " bytes, SHA-256 " + read[rel] + "; the release's: " + f.Bytes + ", " + f.Sha256 + ")");
            return b;
        }

        public EarthData Data => data ??= Kept(EarthData.Load(Open, true));

        // Readers may drop a file that fails its own checks; a file that was read must have been kept.
        EarthData Kept(EarthData d)
        {
            void Must(string name, object kept)
            {
                if (kept != null) return;
                foreach (string rel in new[] { "mod/earthdata/" + name, "store/" + EarthDataStore.Subfolder + "/" + name })
                    if (read.ContainsKey(rel)) throw Fail(rel + " was read but its check dropped it (not the file this build reads)");
            }
            Must(LakeDepthData.FileName, d.Dataset.LakeDepths);
            Must(LakeDepthData.FileName2, d.Dataset.LakeDepths2);
            Must(LakeCourseLevels.FileName, d.Dataset.LakeCourseLevels);
            // Decode weatherground.bin eagerly so damage is checked; its in-memory decode adds no file reads.
            if (read.ContainsKey("mod/earthdata/" + WeatherGround.FileName) || read.ContainsKey("store/" + EarthDataStore.Subfolder + "/" + WeatherGround.FileName))
                _ = d.WeatherGround;
            return d;
        }

        Stream Open(string name)
        {
            string rel = "mod/earthdata/" + name, own = Path.Combine(ModRoot, "earthdata", name);
            byte[] b = System.IO.File.Exists(own) && !Hidden.Contains(rel) ? File(rel, own)
                : EarthDataStore.Lists(name) ? StoreData(name, EarthDataStore.Files)
                : throw Fail(rel + " is missing (" + own + "), and the data store has no file of that name");
            return new MemoryStream(b, 0, b.Length, false, true);
        }

        string Glo90(string name, out string rel)
        {
            rel = "store/glo90/" + name;
            return Path.Combine(StoreRoot(rel), "glo90", name);
        }

        byte[] Glo90File(string name)
        {
            string path = Glo90(name, out string rel);
            return File(rel, path);
        }

        public DamRemovalData Dams(EarthParams p)
        {
            int rules = Math.Min(p.DamRules, DamRemovalData.NewestRules);
            byte[] f = Glo90File(DamRemovalData.FileNameFor(rules));
            if (!DamRemovalData.IsExpected(f, rules, out string why)) throw Fail("the dam file: " + why);
            return DamRemovalData.Read(f);
        }

        public RiverFlowData Flow(EarthParams p)
        {
            int rules = Math.Min(p.FlowRules, RiverFlowData.FileVersion);
            byte[] f = Glo90File(RiverFlowData.FileNameFor(rules));
            if (!RiverFlowData.IsExpected(rules, f, out string why)) throw Fail("the river flow file: " + why);
            return RiverFlowData.Read(f);
        }

        byte[] Resource(string name)
        {
            using var s = typeof(ProbeSources).Assembly.GetManifestResourceStream(name) ?? throw Fail("the embedded " + name + " is missing from this Earth build");
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }

        Glo90Heights releaseHeights;

        public FineElevation Fine(EarthParams p)
        {
            byte[] tileList = Resource("EarthMap.glo90-tiles.bin");
            try { releaseHeights = Glo90Heights.Read(Resource(Glo90Heights.ResourceName), tileList); }
            catch (InvalidDataException e) { throw Fail("the embedded " + Glo90Heights.ResourceName + " can't be read: " + e.Message); }
            var fine = new FineElevation(TileFolder ?? Path.Combine(StoreRoot("store/glo90"), "glo90"), tileList) { ReadOnly = true, VerifyEveryLoad = true, Verify = VerifyTile };
            fine.FellBack = (latS, lonW) => Fail("GLO-90 square " + DemTiles.ShortName(latS, lonW) + " was kept on the built-in heights for good");
            fine.FellBackForSession = (latS, lonW) => Fail("GLO-90 square " + DemTiles.ShortName(latS, lonW) + " was kept on the built-in heights for this session");
            fine.SetFallback(Array.Empty<int>());
            return fine;
        }

        bool? VerifyTile(int latS, int lonW, byte[] file, DemTiles.Tile tile)
        {
            string rel = "store/glo90/" + DemTiles.ShortName(latS, lonW) + FineElevation.FileExtension;
            if (Hidden.Contains(rel)) throw Fail(rel + " is missing (hidden)");
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
            // Verify every load so an evicted tile read again must still have the same bytes.
            if (read.TryGetValue(rel, out string before) && before != sha) throw Fail(rel + " changed between two reads in this run (SHA-256 " + before + ", then " + sha + ")");
            read[rel] = sha;
            if (!releaseHeights.TryGet(latS, lonW, out ulong want)) throw Fail(rel + " is a tile the release's heights list has no checksum for");
            ulong have = tile.HeightsChecksum != 0 ? tile.HeightsChecksum : DemTiles.Checksum(tile.Heights);
            if (have != want) throw Fail(rel + " is not the release's tile (heights checksum " + have.ToString("X16") + ", the release's " + want.ToString("X16") + "; file SHA-256 " + sha + ")");
            return true;
        }

        public bool DamHeights(EarthParams p, DamRemovalData dams)
            => p.DamCourseError == null ? true : throw Fail("the dam file was made for other river courses: " + p.DamCourseError);

        public LakeOutlineData LakeOutlines(EarthParams p, int version)
        {
            byte[] f = Glo90File(LakeOutlineData.FileNameFor(version));
            if (!LakeOutlineData.IsExpected(version, f, out string why)) throw Fail("the lake outlines: " + why);
            return LakeOutlineData.Read(f);
        }

        public LakeOutlineData RiverOutlines(EarthParams p)
        {
            // The game reads version 1 only for saves keeping GLO-90 dams; no probe world does.
            int version = RiverOutlineData.Usable(p.RiverOutlines);
            byte[] f = Glo90File(RiverOutlineData.FileName(version));
            if (!RiverOutlineData.IsExpected(version, f, out string why)) throw Fail("the river outlines: " + why);
            return RiverOutlineData.Read(f);
        }

        public StreamData Streams(EarthParams p)
        {
            byte[] f = Glo90File(StreamData.FileName);
            if (!StreamData.IsExpected(f, out string why)) throw Fail("the streams layer: " + why);
            return StreamData.Read(f);
        }

        public void Attached(EarthModelBuilder.Glo90Layer layer, TerrainModel model, EarthParams p)
        {
            if (layer == EarthModelBuilder.Glo90Layer.LakeDepthsMissing)
                throw Fail("this world's lake rules read " + LakeDepthData.FileNameFor(p.LakeRules) + ", which this Earth build lacks");
            Layers.Add(layer);
        }

        byte[] Asset(string location)
        {
            int colon = location.IndexOf(':');
            string domain = location.Substring(0, colon), path = location.Substring(colon + 1);
            string rel = "mod/assets/" + domain + "/" + path;
            string file = Path.Combine(ModRoot, "assets", domain, path.Replace('/', Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(file) && !Hidden.Contains(rel)) return File(rel, file);
            if (System.IO.File.Exists(file + PackedAssets.Suffix) && !Hidden.Contains(rel + PackedAssets.Suffix))
                return EarthBinary.UnbrotliAll(File(rel + PackedAssets.Suffix, file + PackedAssets.Suffix), 0, "packed asset");
            return null;
        }

        string Text(string location)
        {
            byte[] d = Asset(location) ?? throw Fail("mod/assets/" + location.Replace(':', '/') + " is missing from " + ModRoot);
            return d.Length >= 3 && d[0] == 0xEF && d[1] == 0xBB && d[2] == 0xBF ? System.Text.Encoding.UTF8.GetString(d, 3, d.Length - 3) : System.Text.Encoding.UTF8.GetString(d);
        }

        byte[] Grid(string location) => Asset(location) ?? StoreData(location.Substring(location.LastIndexOf('/') + 1), EarthDataStore.Files);

        public ClimateZones Zones(EarthParams p) => new ClimateZones(Text("earth:config/zones.json"), p.AridityRules >= 1, p.ZoneRules);
        public SoilSiteGrid Soils() => SoilSiteGrid.Read(Grid(SoilSiteGrid.Asset));
        public WetlandGrid Wetlands() => WetlandGrid.Read(Grid(WetlandGrid.Asset));
        public WetlandGrid WetlandCuts(EarthParams p) => WetlandGrid.Read(Grid(WetlandGrid.CutsAsset(p.WetlandRules)));
        public FloodplainGrid Floodplains() => FloodplainGrid.Read(Grid(FloodplainGrid.Asset));

        public (string rules, RoadData data) Roads(EarthParams p)
            => (Text(RoadRules.Asset(p.RoadRules)), RoadData.Read(StoreData(p.RoadFile, RoadData.Files), p.RoadFile));
    }

    public sealed class ProbeDataMissing : Exception
    {
        public ProbeDataMissing(string message) : base(message) { }
    }
}
