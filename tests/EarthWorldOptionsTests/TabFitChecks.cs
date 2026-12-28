using System.Buffers.Binary;
using System.Text.Json;

/// <summary>
/// EA-0455: the Earth tab's names fit the closed box of a dropdown, and its help texts a 1080 screen at scale 1.5. The names are measured with the widths of the menu's own font (Montserrat, from the installed game) at 14 units.
/// Seen in the menu of 1.23.0-pre.4: "Regional rock, real distribution of ores" (268) is whole, "1:100 · 433 152 × 200 192 blocks (default)" (273) was cut.
/// </summary>
static class TabFitChecks
{
    const double BoxUnits = 269, FontUnits = 14;
    /// <summary>A help text of 1,600 characters was 1,350 pixels high at scale 1.5; 1,200 fit on 1080.</summary>
    const int HelpCharacters = 1200;

    public static void Run(string root, string game, Action<bool, string> check)
    {
        using var lang = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "assets", "game", "lang", "worldconfig-en.json")));
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
        string Text(string key) => lang.RootElement.TryGetProperty(key, out var v) ? v.GetString() : null;
        var width = Widths(File.ReadAllBytes(Path.Combine(game, "assets", "game", "fonts", "Montserrat-Regular.ttf")));
        double Units(string s) => s.EnumerateRunes().Sum(r => width(r.Value)) * FontUnits;
        check(Math.Abs(Units("1:100 · 433 152 × 200 192 blocks (default)") - 273) < 3, "the menu's font is measured as when the names were seen cut");
        int names = 0, helps = 0;
        foreach (var a in config.RootElement.GetProperty("worldConfigAttributes").EnumerateArray())
        {
            if (a.TryGetProperty("onCustomizeScreen", out var on) && !on.GetBoolean()) continue;
            string code = a.GetProperty("code").GetString(), help = Text("worldattribute-" + code + "-desc");
            if (help != null) { helps++; check(help.Length <= HelpCharacters, $"{code}'s help has {help.Length} characters, at most {HelpCharacters}"); }
            if (!a.TryGetProperty("values", out var values)) continue;
            foreach (var v in values.EnumerateArray())
            {
                string name = Text("worldconfig-" + code + "-" + v.GetString());
                check(name != null, $"{code}'s choice {v.GetString()} has a name"); if (name == null) continue;
                names++; check(Units(name) <= BoxUnits, $"\"{name}\" is {Units(name):F0} units wide, the box {BoxUnits:F0}");
            }
        }
        check(names > 80 && helps > 25, $"{names} names and {helps} help texts of the Earth tab were measured");
    }

    /// <summary>A TrueType font's advance width by character, in parts of its em (tables head, hhea, hmtx and the cmap's format 4).</summary>
    static Func<int, double> Widths(byte[] f)
    {
        int U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(o)); int I32(int o) => BinaryPrimitives.ReadInt32BigEndian(f.AsSpan(o));
        int Table(string tag) => Enumerable.Range(0, U16(4)).Select(i => 12 + 16 * i).First(o => System.Text.Encoding.ASCII.GetString(f, o, 4) == tag) is var at ? I32(at + 8) : 0;
        int em = U16(Table("head") + 18), wide = U16(Table("hhea") + 34), hmtx = Table("hmtx"), cmap = Table("cmap");
        int map = Enumerable.Range(0, U16(cmap + 2)).Select(i => cmap + I32(cmap + 4 + 8 * i + 4)).First(o => U16(o) == 4), segments = U16(map + 6) / 2, ends = map + 14, starts = ends + 2 * segments + 2, deltas = starts + 2 * segments, offsets = deltas + 2 * segments;
        return c =>
        {
            for (int s = 0; s < segments; s++)
            {
                if (c > U16(ends + 2 * s)) continue; if (c < U16(starts + 2 * s)) break;
                int offset = U16(offsets + 2 * s), glyph = offset == 0 ? c : U16(offsets + 2 * s + offset + 2 * (c - U16(starts + 2 * s)));
                if (offset != 0 && glyph == 0) break;
                return U16(hmtx + 4 * Math.Min((glyph + U16(deltas + 2 * s)) & 0xFFFF, wide - 1)) / (double)em;
            }
            throw new InvalidDataException("the menu's font has no character " + c);
        };
    }
}
