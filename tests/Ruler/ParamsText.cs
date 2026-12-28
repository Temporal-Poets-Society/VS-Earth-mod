using System.Globalization;
using System.Reflection;
using System.Text;
using EarthMap;

namespace EarthRuler;

/// <summary>
/// A world's saved params as text, one line per saved field (sorted by name): <c>Name=i:5</c>, <c>l:</c>, <c>b:</c>,
/// <c>s:</c>, <c>d:&lt;16 hex of the double's bits&gt; (readable)</c>. The format of tests/SavedWorldDigestTests/worlds, so
/// the published releases' files are read as they are. Fields a file lacks stay 0 (as an older save reads); a field this
/// build lacks fails (a saved field must never go). The story locations' flat zones (Zones, the one list) are one line each,
/// in their order: <c>Zones=z:code|x|z|radius|blend|targetTop|halfX|halfZ</c>, the doubles as their bits (before, the text
/// left them out, and a real world's params lost the 4 or 5 zones its first start had placed). A field of any other kind
/// fails Write, and so do fields this build does not know (protobuf-net keeps them, EarthParams.HasUnknownFields) and a
/// string with a line break (one line per field): nothing saved is dropped or cut without a word (gate 1 part 2, M6).
/// </summary>
public static class ParamsText
{
    public static EarthParams Read(string file)
    {
        var p = new EarthParams();
        foreach (string line in File.ReadAllLines(file))
        {
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            Set(p, line[..eq], line[(eq + 1)..]);
        }
        return p;
    }

    /// <summary>One field from its text value (<c>i:5</c> and the like).</summary>
    public static void Set(EarthParams p, string name, string rest)
    {
        // (a matrix row's change that clears a saved string or the zones: the text format has no line for a null one)
        if (rest == "null") { (typeof(EarthParams).GetField(name) ?? throw new InvalidDataException("this Earth has no EarthParams." + name)).SetValue(p, null); return; }
        char t = rest[0];
        string val = rest[2..];
        if (t == 'z')
        {
            if (name != nameof(EarthParams.Zones)) throw new InvalidDataException("a zone line for " + name);
            var z = val.Split('|');
            if (z.Length != 8) throw new InvalidDataException("a zone line of " + z.Length + " parts: " + val);
            static double D(string h) => BitConverter.Int64BitsToDouble(Convert.ToInt64(h, 16));
            (p.Zones ??= new List<FlatZoneData>()).Add(new FlatZoneData
            {
                Code = z[0], X = D(z[1]), Z = D(z[2]), Radius = D(z[3]), Blend = D(z[4]),
                TargetTop = int.Parse(z[5], CultureInfo.InvariantCulture), HalfX = D(z[6]), HalfZ = D(z[7]),
            });
            return;
        }
        var f = typeof(EarthParams).GetField(name) ?? throw new InvalidDataException("this Earth has no EarthParams." + name + " (a saved field must never go)");
        object v = t switch
        {
            'd' => BitConverter.Int64BitsToDouble(Convert.ToInt64(val[..16], 16)),
            'i' => int.Parse(val, CultureInfo.InvariantCulture),
            'l' => long.Parse(val, CultureInfo.InvariantCulture),
            'b' => bool.Parse(val),
            's' => val,
            _ => throw new InvalidDataException("type " + t),
        };
        f.SetValue(p, v);
    }

    public static string Write(EarthParams p)
    {
        if (p.HasUnknownFields) throw new NotSupportedException("these params hold fields this Earth does not know (a newer Earth saved them): the text would drop them");
        var sb = new StringBuilder();
        foreach (var f in typeof(EarthParams).GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            if (f.GetCustomAttributes().All(a => a.GetType().Name != "ProtoMemberAttribute")) continue;
            object v = f.GetValue(p);
            if (v is double d) sb.Append(f.Name).Append("=d:").Append(BitConverter.DoubleToInt64Bits(d).ToString("X16")).Append(" (").Append(d.ToString("R", CultureInfo.InvariantCulture)).Append(")\n");
            else if (v is int or long or bool) sb.Append(f.Name).Append('=').Append(v is bool ? "b" : v is int ? "i" : "l").Append(':').Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append('\n');
            else if (v is string s)
            {
                if (s.IndexOfAny(new[] { '\n', '\r' }) >= 0) throw new NotSupportedException("EarthParams." + f.Name + " holds a line break: the text (one line per field) would cut it");
                sb.Append(f.Name).Append("=s:").Append(s).Append('\n');
            }
            else if (v is List<FlatZoneData> zones)
            {
                static string H(double d) => BitConverter.DoubleToInt64Bits(d).ToString("X16");
                foreach (var z in zones)
                {
                    if (z.Code != null && z.Code.IndexOfAny(new[] { '|', '\n', '\r' }) >= 0) throw new InvalidDataException("a zone code with '|' or a line break: " + z.Code);
                    sb.Append(f.Name).Append("=z:").Append(string.Join("|", z.Code, H(z.X), H(z.Z), H(z.Radius), H(z.Blend),
                        z.TargetTop.ToString(CultureInfo.InvariantCulture), H(z.HalfX), H(z.HalfZ))).Append('\n');
                }
            }
            else if (v != null) throw new NotSupportedException("EarthParams." + f.Name + " (" + v.GetType().Name + ") has no text form: it would be dropped");
        }
        return sb.ToString();
    }
}
