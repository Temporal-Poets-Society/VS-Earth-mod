using System.IO;

namespace EarthMap.Core
{
    /// <summary>
    /// All that a world's river courses leave in its terrain model once the world runs: the network, what the arid rules read
    /// per reach, the dry fans, and what the build did to the courses. Laying them out is most of a model's build, so a start
    /// takes this from the model cache where it can.
    /// </summary>
    internal sealed class RiverBuild
    {
        public const string CachePart = "rivers";

        /// <summary>Null for a world without rivers.</summary>
        public RiverNetwork Network;
        /// <summary>TerrainModel.WetSourceFlow and the courses it keeps of the reaches that may run dry (null without arid river
        /// rules).</summary>
        public double[] WetSourceFlow;
        public (float[] Lat, float[] Lon)[] DryReachCourses;
        public WadiFans DryFans;
        /// <summary>EarthParams' fields of the same names.</summary>
        public int DamCourseLevels, FlowReroutes;
        public string DamCourseError;

        /// <summary>What the rivers are built from that the cache's key doesn't hold: the options and data as this start has them. A
        /// data file that couldn't be read leaves others, for that start alone.</summary>
        public static string ReadFrom(EarthData data, RiverBuildOptions options) => data.View.Choice + " " + options;

        public void Write(BinaryWriter w, string readFrom)
        {
            w.Write(readFrom);
            w.Write(DamCourseLevels);
            w.Write(FlowReroutes);
            w.Write(DamCourseError != null);
            if (DamCourseError != null) w.Write(DamCourseError);
            w.Write(Network != null);
            if (Network == null) return;
            Network.Write(w);
            w.Write(WetSourceFlow != null);
            if (WetSourceFlow == null) return;
            w.WriteArray(WetSourceFlow);
            w.WriteArrays(System.Array.ConvertAll(DryReachCourses, c => c.Lat));
            w.WriteArrays(System.Array.ConvertAll(DryReachCourses, c => c.Lon));
            DryFans.Write(w);
        }

        /// <summary>Null when it was built from other data.</summary>
        public static RiverBuild Read(BinaryReader r, EarthGeometry geo, RiverBuildOptions options, string readFrom)
        {
            if (r.ReadString() != readFrom) return null;
            var b = new RiverBuild { DamCourseLevels = r.ReadInt32(), FlowReroutes = r.ReadInt32(), DamCourseError = r.ReadBoolean() ? r.ReadString() : null };
            if (!r.ReadBoolean()) return b;
            b.Network = new RiverNetwork(geo, options, r);
            if (!r.ReadBoolean()) return b;
            b.WetSourceFlow = r.ReadArray<double>();
            float[][] lat = r.ReadArrays<float>(), lon = r.ReadArrays<float>();
            b.DryReachCourses = new (float[], float[])[lat.Length];
            for (int i = 0; i < lat.Length; i++) b.DryReachCourses[i] = (lat[i], lon[i]);
            b.DryFans = new WadiFans(r);
            return b;
        }
    }
}