using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EarthMap.Core;

namespace EarthMap.Probing
{
    public sealed class Probe
    {
        /// <summary>Stable probe interface version; adding a member raises it.</summary>
        public const int InterfaceVersion = 3;

        readonly TerrainModel model;

        public EarthParams Params { get; }

        public ProbeSources Sources { get; }

        Probe(TerrainModel model, EarthParams p, ProbeSources sources)
        {
            this.model = model;
            Params = p;
            Sources = sources;
        }

        public static Probe Live(TerrainModel model, EarthParams p) => new(model ?? throw new ArgumentNullException(nameof(model)), p, null);

        public static Probe Offline(EarthParams p, string modRoot, string store)
        {
            Refused(p);
            var sources = new ProbeSources(modRoot, store);
            var probe = new Probe(sources.Build(p), p, sources);
            probe.Check();
            return probe;
        }

        public static Probe Offline(EarthParams p, ProbeSources sources)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            Refused(p);
            var probe = new Probe(sources.Build(p), p, sources);
            probe.Check();
            return probe;
        }

        // EA-0284: the server refuses these saved params (EarthMapSystem.InitWorld), so no offline model stands for them.
        static void Refused(EarthParams p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (p.HasUnknownFields) throw new ProbeDataMissing("the params hold fields this build does not know (a newer Earth saved them; the server refuses such a world)");
            if (p.RulesNewerThanBuild() is { Count: > 0 } newer) throw new ProbeDataMissing("the params' " + string.Join(", ", newer) + " are newer than this build's (the server refuses such a world)");
            if (p.Enabled && p.OlderThanSupported() is string older) throw new ProbeDataMissing("the server refuses these params: " + older);
        }

        void Check()
        {
            if (Sources != null && Sources.Failures.Count > 0)
            {
                var all = Sources.Failures.ToList();
                throw new ProbeDataMissing(all[0] + (all.Count > 1 ? " (and " + (all.Count - 1) + " more)" : ""));
            }
            if (model.Data != null)
                foreach (var (name, get) in DataErrors)
                    if (get(model.Data) is string why) throw new ProbeDataMissing("EarthData." + name + ": " + why);
            // EA-0284: substitutes that set no error property (the server only logs the first)
            if (model.Data != null && Params.ClimateData > 0 && model.Data.ClimateFixApplied != Params.ClimateData)
                throw new ProbeDataMissing("the world's climate fix v" + Params.ClimateData + " is not this build's data (it took v" + model.Data.ClimateFixApplied + ")");
            if (Params.LakeRules >= 1 && model.LakeOutlines != null && model.LakeDepths == null)
                throw new ProbeDataMissing("the world's lake rules " + Params.LakeRules + " have no lake depths in this build");
            if (model.Fine?.FallbackKeys is { Length: > 0 } kept)
                throw new ProbeDataMissing(kept.Length + " GLO-90 square(s) kept on the built-in heights for good (south, west): " + string.Join("; ", kept.Take(8).Select(k =>
                {
                    FineElevation.FromKey(k, out int latS, out int lonW);
                    return latS + ", " + lonW;
                })) + (kept.Length > 8 ? "; ..." : ""));
            if (model.Fine != null && FineElevation.BuiltInOnly) throw new ProbeDataMissing("this thread reads the built-in heights only (FineElevation.BuiltInOnly): a probe does not read here");
            long missed = model.Fine != null ? model.Fine.MissedReadsHere : 0;
            if (missed > 0) throw new ProbeDataMissing(missed + " GLO-90 read(s) met a tile the store lacks (or a sweep thread's built-in-only read) and took other heights");
        }

        static readonly (string Name, Func<EarthData, string> Get)[] DataErrors = typeof(EarthData)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string) && p.Name.EndsWith("Error", StringComparison.Ordinal) && p.GetMethod != null)
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => (p.Name, (Func<EarthData, string>)Delegate.CreateDelegate(typeof(Func<EarthData, string>), p.GetMethod)))
            .ToArray();

        /// <summary>Throws on missing or substituted data without reading anything.</summary>
        public void Healthy() => Check();

        T Checked<T>(T value)
        {
            Check();
            return value;
        }

        public static EarthParams ReadParams(byte[] saved) => Vintagestory.API.Util.SerializerUtil.Deserialize<EarthParams>(saved);

        public static byte[] WriteParams(EarthParams p) => Vintagestory.API.Util.SerializerUtil.Serialize(p);

        public int MapHeight => model.Vertical.MapHeight;
        public int SeaLevel => model.SeaLevel;

        public (double X, double Z) FromGeo(double lat, double lon)
        {
            model.Geometry.FromGeo(lat, lon, out double x, out double z);
            return (x, z);
        }

        public (double Lat, double Lon) ToGeo(double x, double z)
        {
            var g = model.Geometry.ToGeo(x, z);
            return (g.Lat, g.Lon);
        }

        public int Height(double x, double z) => Checked(model.GetColumn(x, z).Top);

        public ProbeValues Column(double x, double z) => Checked(ProbeValues.Of(model.GetColumn(x, z)));

        public ProbeValues SettledColumn(double x, double z)
        {
            long bx = (long)Math.Floor(x), bz = (long)Math.Floor(z);
            int cx = (int)(bx >> 5), cz = (int)(bz >> 5);
            TerrainModel.Column c;
            lock (settled)
            {
                settler ??= new ChunkSettler(model.Rivers != null, model.Rivers?.PoolLayout >= 11, (ax, az) => ColumnStore.At(model, ax, az),
                    (ax, az) => ColumnStore.Near(model, ax, az), model.TerrainGeoAt, (lat, lon) => { model.ClimateAt(lat, lon, out double t, out _, out _); return t; });
                if (!settled.TryGetValue((cx, cz), out var ext))
                {
                    // The 64-chunk bound covers row-wise reads across four chunks for a few places at a time.
                    if (settled.Count >= 64) settled.Clear();
                    ext = settler.NewScratch();
                    settler.Settle(cx, cz, ext);
                    settled[(cx, cz)] = ext;
                }
                c = ext[settler.Own((int)(bx - ((long)cx << 5)), (int)(bz - ((long)cz << 5)))];
            }
            return Checked(ProbeValues.Of(c));
        }

        ChunkSettler settler;
        readonly Dictionary<(int, int), TerrainModel.Column[]> settled = new();

        public ProbeValues ColumnWithoutReservations(double x, double z) => Checked(ProbeValues.Of(model.GetColumnWithoutReservations(x, z)));

        public int ClimatePixel(double x, double z, int geologic = 0, float tempMul = 1f, float rainMul = 1f) => Checked(model.ClimatePixel(x, z, geologic, tempMul, rainMul));

        public ProbeValues Climate(double lat, double lon) => Checked(ProbeValues.Of(model.Data.SampleClimate(lat, lon)));

        public int ForestMap(double x, double z, int vanilla) => Checked(model.ForestMapValue(x, z, vanilla));
        public double ForestPotential(double x, double z) => Checked(model.ForestPotential(x, z));
        public double ShrubPotential(double x, double z) => Checked(model.ShrubPotential(x, z));

        /// <summary>Open-land class at a position, or -1 when the world has no open land.</summary>
        public int OpenLandClass(double x, double z) => Checked(model.OpenLand != null ? model.OpenLand.ClassOf(x, z) : -1);

        /// <summary>Share of vanilla tree tries kept, or -1 when the world has no open land.</summary>
        public double TreeKeep(double x, double z) => Checked(model.OpenLand != null ? model.OpenLand.TreeKeep(x, z) : -1);

        public IReadOnlyList<string> Describe()
        {
            var lines = new List<string>
            {
                "interface " + InterfaceVersion,
                "size " + model.Geometry.RingLength + " ring, height " + MapHeight + ", sea " + SeaLevel,
                "glo90 " + (model.Fine != null ? "rules " + model.FineRules : "no"),
                "rivers " + (model.Rivers != null ? "yes" : "no"),
                "streams " + (model.Streams != null ? "yes" : "no"),
                "lake outlines " + (model.LakeOutlines != null ? "yes" : "no") + ", depths " + (model.LakeDepths != null ? "yes" : "no"),
                "river outlines " + (model.RiverOutlines != null ? "yes" : "no"),
                "flow " + (model.Flow != null ? "rules " + model.FlowRules : "no"),
                "channels " + (model.Channels != null ? "yes" : "no") + ", straits " + (model.Straits != null ? "yes" : "no"),
                "coasts " + (model.Coasts != null ? "yes" : "no") + ", islands " + (model.Islands != null ? "yes" : "no") + ", works " + (model.Works != null ? "rules " + model.WorksRules : "no"),
                "zones " + (model.Zones != null ? "yes" : "no") + ", soils " + (model.Soils != null ? "yes" : "no") + ", wetlands " + (model.Wetlands != null ? "yes" : "no") +
                    ", floodplains " + (model.Floodplains != null ? "yes" : "no") + ", open land " + (model.OpenLand != null ? "rules " + model.ForestRules : "no") +
                    ", fire " + (model.Fire != null ? "yes" : "no"),
                "flat zones " + model.FlatZones.Count + ", sealed " + model.PlanSealed,
            };
            if (Sources != null)
            {
                lines.Add("glo90 layers " + string.Join(",", Sources.Layers));
                foreach (var (path, sha) in Sources.Read) lines.Add("read " + path + " " + sha);
            }
            return lines;
        }

    }

    /// <summary>Record fields in ordinal name order, each as its exact bits.</summary>
    public readonly struct ProbeValues
    {
        public readonly string[] Names;
        public readonly ulong[] Bits;

        ProbeValues(string[] names, ulong[] bits) { Names = names; Bits = bits; }

        static readonly Dictionary<Type, FieldInfo[]> fields = new();

        public static ProbeValues Of(object record)
        {
            var t = record.GetType();
            FieldInfo[] fs;
            lock (fields)
                if (!fields.TryGetValue(t, out fs))
                    fields[t] = fs = t.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
            var bits = new ulong[fs.Length];
            for (int i = 0; i < fs.Length; i++) bits[i] = BitsOf(fs[i].GetValue(record));
            return new ProbeValues(fs.Select(f => f.Name).ToArray(), bits);
        }

        /// <summary>Returns exact bits, preserving IEEE -0.0 and NaN payloads.</summary>
        public static ulong BitsOf(object v) => v switch
        {
            double d => (ulong)BitConverter.DoubleToInt64Bits(d),
            float f => (uint)BitConverter.SingleToInt32Bits(f),
            int i => (ulong)(long)i,
            long l => (ulong)l,
            bool b => b ? 1UL : 0UL,
            byte y => y,
            sbyte sy => (ulong)(long)sy,
            short sh => (ulong)(long)sh,
            ushort us => us,
            uint ui => ui,
            ulong ul => ul,
            char c => c,
            null => 0,
            Enum e => unchecked((ulong)Convert.ToInt64(e)),
            _ => throw new NotSupportedException("a probe record field of type " + v.GetType().Name + " has no exact bits"),
        };
    }
}
