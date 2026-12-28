using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>
    /// SHA-256 of what generation reads from the grid and a rules file (the grid's bytes, the parsed rules; not notes, URLs,
    /// labels or whitespace), and of the 30″ rock set's name. Saved with each world (EarthParams.GeologyProviderSignature);
    /// a change is logged and stored. The text format is frozen: worlds of every version compare against it.
    /// </summary>
    public static class GeologyFingerprint
    {
        public static string Of(GeologyRules rules, GeologyGrid grid, string rockSet, string unmappedRock)
        {
            var sb = new StringBuilder();
            static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            sb.Append("v=").Append(rules.Version).Append('\n');
            sb.Append("lith=").Append(Convert.ToHexString(SHA256.HashData(grid.SourceLithology))).Append('\n');
            sb.Append("sed=").Append(Convert.ToHexString(SHA256.HashData(grid.SourceSediment))).Append('\n');
            // rules 5's fields join only where set, so the fingerprints of rules 1 to 4 stay as they were
            foreach (var m in rules.Materials)
                sb.Append("m=").Append(m.Id).Append('|').Append(m.Vanilla).Append('|').Append(m.Provider).Append('|').Append(m.Asset).Append(m.Layers != null ? "|layers=" + m.Layers : "").Append('\n');
            foreach (var p in rules.Profiles.Values.OrderBy(p => p.Id, StringComparer.Ordinal))
            {
                sb.Append("p=").Append(p.Id).Append('|').Append(p.Basement);
                foreach (var b in p.Beds) sb.Append('|').Append(b.Material).Append(':').Append(N(b.Fraction));
                if (p.Andalusite) sb.Append("|andalusite");
                sb.Append('\n');
            }
            foreach (var kv in rules.Classes.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("c=").Append(kv.Key).Append(':').Append(kv.Value).Append('\n');
            foreach (var p in rules.Provinces)
            {
                sb.Append("v=").Append(p.Id).Append('|').Append(p.Profile).Append('|');
                foreach (var v in p.Polygon) sb.Append(N(v[0])).Append(',').Append(N(v[1])).Append(';');
                if (p.Lithology != null) sb.Append('|').Append(string.Join(",", p.Lithology));
                sb.Append('\n');
            }
            foreach (var s in rules.SaltSites) sb.Append("s=").Append(s.Id).Append('|').Append(N(s.Lat)).Append('|').Append(N(s.Lon)).Append('|').Append(N(s.RadiusKm)).Append('\n');
            sb.Append("keep=").Append(string.Join(",", rules.Preserve)).Append('\n');
            if (rules.Generation is { } g)
            {
                sb.Append("g=").Append(N(g.FillRadiusCells.Value)).Append('|').Append(string.Join(",", g.FillLithology)).Append('|').Append(N(g.VoronoiJitter.Value)).Append('|')
                  .Append(N(g.WarpLowWavelengthCells.Value)).Append('|').Append(N(g.WarpLowAmplitudeCells.Value)).Append('|').Append(N(g.StrataThicknessPerSeaLevel.Value)).Append('|')
                  .Append(N(g.DatumRadiusCells.Value)).Append('|').Append(N(g.DatumUndulation.Value)).Append('|').Append(N(g.ThicknessVariation.Value)).Append('|');
                foreach (var kv in g.GravelCoverage.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append(kv.Key).Append(':').Append(N(kv.Value)).Append(',');
                sb.Append('\n');
                // rules 3 and later (rules 2's file has no covered fill, so its fingerprint stays as pinned, golden-v2.json)
                if (g.CoveredFillRadiusCells is double gc) sb.Append("gc=").Append(N(gc)).Append('\n');
            }
            if (rules.Litho is { } l)
            {
                foreach (var pat in l.Patterns) sb.Append("lp=").Append(pat[0]).Append(':').Append(pat[1]).Append('\n');
                foreach (var kv in l.Classes.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("lc=").Append(kv.Key).Append(':').Append(kv.Value).Append('\n');
                sb.Append("lnb=").Append(string.Join(",", l.NotBedrock ?? Array.Empty<string>())).Append('\n');
                sb.Append("rocks=").Append(rockSet ?? "-").Append('\n');
                if (unmappedRock != null) sb.Append("unmapped=").Append(unmappedRock).Append('\n');
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }
    }
}
