using System;
using System.Collections.Generic;
using System.Globalization;

namespace EarthMap.Core
{
    /// <summary>
    /// Builds chambers, conduits, craters, ash and lava lakes for mountain landforms in the GVP's Holocene catalogue, with
    /// persistent lakes from the historical record. Real sizes keep each body tied to its recorded volcano rather than to
    /// random placement.
    /// </summary>
    public static partial class Geothermal
    {
        /// <summary>The GVP's volcanic landform (tools/bake_geothermal_sites.py writes these numbers; its three Minor ones are one).</summary>
        public enum Landform : byte { Composite, Shield, Caldera, Cluster, Minor }

        /// <summary>The family of a volcano's magma, from the GVP's major rock type (tools/bake_geothermal_sites.py writes these
        /// numbers; geothermal rules 3, decision 0078): basaltic (basalt, trachybasalt, foidite), intermediate (andesite,
        /// trachyandesite, phonolite, trachyte) or silicic (dacite, rhyolite). Unknown takes the landform's: shields basaltic,
        /// the others intermediate (<see cref="Volcano.MagmaFamily"/>).</summary>
        public enum Magma : byte { Unknown, Basaltic, Intermediate, Silicic }

        /// <summary>A persistent lava lake (lake and crater radius, crater depth in metres). The vent is searched for within
        /// <see cref="SearchM"/> of the GVP's place, or of <see cref="Lat"/>/<see cref="Lon"/> where the lake is elsewhere.</summary>
        public sealed class LavaLakeSite
        {
            public readonly int Number;
            public readonly string Name;
            public readonly double Lat, Lon, RadiusM, CraterRadiusM, CraterDepthM, SearchM;
            public LavaLakeSite(int number, string name, double lat, double lon, double radiusM, double craterRadiusM, double craterDepthM, double searchM)
            {
                Number = number; Name = name; Lat = lat; Lon = lon; RadiusM = radiusM; CraterRadiusM = craterRadiusM; CraterDepthM = craterDepthM; SearchM = searchM;
            }
        }

        /// <summary>The volcanoes with persistent lava lakes (0057 part 2), by GVP number. Kilauea's is Halemaumau, in the
        /// southwest of its caldera; Ambrym's Marum. Read from the embedded data/lava-lakes-1.tsv (SU-0013 Vo, target.md 16.4).</summary>
        public static readonly LavaLakeSite[] LavaLakes = ReadLavaLakes();

        static LavaLakeSite[] ReadLavaLakes()
        {
            var table = TsvTable.Open("lava-lakes-1.tsv", "number\tname\tlat\tlon\tradius_m\tcrater_radius_m\tcrater_depth_m\tsearch_m");
            double Coordinate(string token) => token == "NaN" ? double.NaN : table.Number(token);
            return table.Rows(f =>
            {
                string name = table.Name(f[1]);
                if (!int.TryParse(f[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ||
                    number.ToString(CultureInfo.InvariantCulture) != f[0]) throw table.Error($"invalid number '{f[0]}'");
                return new LavaLakeSite(number, name, Coordinate(f[2]), Coordinate(f[3]), table.Number(f[4]), table.Number(f[5]), table.Number(f[6]), table.Number(f[7]));
            });
        }

        public sealed class Volcano
        {
            public readonly int Number;
            public readonly string Name;
            public readonly double Lat, Lon;
            public readonly SiteKind Kind;
            public readonly Landform Form;
            /// <summary>The GVP's summit elevation (m).</summary>
            public readonly int ElevationM;
            /// <summary>Erupting in the game's time (see the class notes).</summary>
            public readonly bool Era;
            public readonly LavaLakeSite Lake;
            /// <summary>The GVP's major rock type as a magma family (Unknown where it has none).</summary>
            public readonly Magma RockMagma;

            public Volcano(int number, string name, double lat, double lon, SiteKind kind, Landform form, int elevationM, bool era, LavaLakeSite lake,
                Magma magma = Magma.Unknown)
            {
                Number = number; Name = name; Lat = lat; Lon = lon; Kind = kind; Form = form; ElevationM = elevationM; Era = era; Lake = lake;
                RockMagma = magma;
            }

            /// <summary>The magma family its interior is built from: the GVP's, or by the landform where it has none.</summary>
            public Magma MagmaFamily => RockMagma != Magma.Unknown ? RockMagma : Form == Landform.Shield ? Magma.Basaltic : Magma.Intermediate;

            public bool Active => Era || Lake != null;
            public bool HasBody => Lake != null || Kind != SiteKind.Uncertain && Form is Landform.Composite or Landform.Shield or Landform.Caldera;
            /// <summary>A summit crater is carved (where the vent is dry land).</summary>
            public bool HasCrater => Lake != null || Active && Form is Landform.Composite or Landform.Shield;
            public double VentLat => Lake != null && !double.IsNaN(Lake.Lat) ? Lake.Lat : Lat;
            public double VentLon => Lake != null && !double.IsNaN(Lake.Lon) ? Lake.Lon : Lon;
        }

        static readonly Volcano[] bodies;

        /// <summary>The volcanoes that get a body, in the baked order.</summary>
        public static IReadOnlyList<Volcano> Bodies => bodies;

        static Volcano[] BuildBodies()
        {
            var lakes = new Dictionary<int, LavaLakeSite>();
            foreach (var l in LavaLakes) lakes[l.Number] = l;
            var list = new List<Volcano>();
            for (int i = 0; i < siteFiles.GvpNumber.Length; i++)
            {
                lakes.TryGetValue(siteFiles.GvpNumber[i], out var lake);
                var v = new Volcano(siteFiles.GvpNumber[i], siteFiles.GvpName[i], siteFiles.GvpLatLon[2 * i], siteFiles.GvpLatLon[2 * i + 1], (SiteKind)siteFiles.GvpKind[i], (Landform)siteFiles.GvpForm[i],
                    siteFiles.GvpElevation[i], siteFiles.GvpEra[i], lake, (Magma)siteFiles.GvpMagma[i]);
                if (v.HasBody) list.Add(v);
            }
            return list.ToArray();
        }

        /// <summary>The GVP's volcano of this name, whether it gets a body or not (for tests and the log); null when there is none.</summary>
        public static Volcano FindVolcano(string name)
        {
            for (int i = 0; i < siteFiles.GvpNumber.Length; i++)
            {
                if (siteFiles.GvpName[i] != name) continue;
                LavaLakeSite lake = null;
                foreach (var l in LavaLakes) if (l.Number == siteFiles.GvpNumber[i]) lake = l;
                return new Volcano(siteFiles.GvpNumber[i], siteFiles.GvpName[i], siteFiles.GvpLatLon[2 * i], siteFiles.GvpLatLon[2 * i + 1], (SiteKind)siteFiles.GvpKind[i], (Landform)siteFiles.GvpForm[i],
                    siteFiles.GvpElevation[i], siteFiles.GvpEra[i], lake, (Magma)siteFiles.GvpMagma[i]);
            }
            return null;
        }
    }
}
