using System;
using System.Globalization;
using EarthMap;
using EarthMap.Core;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;

/// <summary>
/// (EA-0247) The world list's Edit button: the game's Modify world screen reads a save's world configuration as
/// <c>JToken.Parse(WorldConfiguration.ToJsonToken())</c> (WorldConfig.loadFromSavegame, 1.22.7), and ToJsonToken writes a
/// string between quotes without escaping it, so a " or \ in one crashes the game. Earth's start step
/// (EarthWorldOptions.MakeMenuReadable) rewrites those two characters, and only where Earth reads the value the same after:
/// each case here is left exactly as it was, or rewritten to a value Earth reads the same and the Edit screen can open. A
/// second start changes nothing, other keys and other characters are untouched (Codex's review of a87bf928, finding 4: control
/// characters turned into spaces made "0" + U+0001 a valid rain frequency, and \ to / turned a directions link's centre into a
/// refused directions link).
/// </summary>
static class MenuReadableChecks
{
    public static void Run(Action<bool, string> check)
    {
        string key = WorldOptions.SpawnCoordinatesKey;
        var cases = new (string Key, string Text, string Expect)[]
        {
            // Google Maps' degrees, minutes and seconds (the Earth tab's own example): rewritten, read the same
            (key, "56°56'58.6\"N 24°06'18.7\"E", "rewritten"),
            (key, "33°51'24.4\"S 151°12'55.1\"E", "rewritten"),
            (key, "N 56°56'58.6\" E 24°06'18.7\"", "rewritten"),
            (key, "\"56.95, 24.11\"", "either"),
            // nothing to rewrite
            (key, "56°56’58.6”N, 24°06’18.7”E", "same"),
            (key, "56.949600, 24.105200", "same"),
            (key, "https://www.google.com/maps/@56.9496,24.1052,15z", "same"),
            (key, "56.95\t24.11", "same"),
            (key, "56.95\n24.11", "same"),
            (key, "56.95\u000124.11", "same"),
            (key, "", "same"),
            // a directions link written with backslashes: read as its centre now; with / it would be refused (a directions
            // link), so it is left as it is
            (key, "https:\\\\www.google.com\\maps\\dir\\Riga\\Tallinn\\@56.95,24.10,9z", "kept"),
            (key, "C:\\maps\\56.95, 24.11", "either"),
            // number settings: unreadable before and after, so rewritten; a control character is not Earth's to touch
            ("earthRainFrequency", "1.5\"", "rewritten"),
            ("earthRainFrequency", "0\u0001", "same"),
            ("earthStormFrequency", "2\\", "rewritten"),
            // a word setting with a quote: unrecognised before and after
            (WorldOptions.SpawnKey, "riga\"", "rewritten"),
        };
        int controlOpens = 0, controlCases = 0;
        foreach (var (k, text, expect) in cases)
        {
            var wc = new TreeAttribute();
            wc.SetString(k, text);
            wc.SetString("polarEquatorDistance", "100048");
            wc.SetInt("earthRiverWidth", 500);
            wc.SetBool("earthCanals", false);
            bool menuBefore = MenuOpens(wc, out _);
            var changed = EarthWorldOptions.MakeMenuReadable(wc, out var kept);
            string stored = wc.GetString(k);
            bool menuAfter = MenuOpens(wc, out string why);
            string shown = text.Replace("\n", "\\n").Replace("\t", "\\t").Replace("\u0001", "\\u0001");
            bool rewritten = changed.Contains(k), left = kept.Contains(k);
            check(stored == text ? !rewritten : rewritten && EarthWorldOptions.ReadsTheSame(k, text, stored),
                $"EA-0247 [{shown}]: left exactly as it was, or rewritten to a value Earth reads the same (stored [{stored}])");
            check(Reading(k, text) == Reading(k, stored), $"EA-0247 [{shown}]: Earth reads it the same after the start step ({Reading(k, text)} / {Reading(k, stored)})");
            if (rewritten) check(menuAfter, $"EA-0247 [{shown}]: rewritten, the Edit screen opens the world" + (menuBefore ? "" : " (it crashed before)") + (why != null ? ": " + why : ""));
            check(expect switch
            {
                "rewritten" => rewritten,
                "kept" => left && stored == text,
                "same" => !rewritten && !left && stored == text,
                _ => rewritten != left,
            }, $"EA-0247 [{shown}]: {expect} (rewritten {rewritten}, kept {left})");
            check(EarthWorldOptions.MakeMenuReadable(wc, out _).Count == 0, $"EA-0247: a second start changes nothing for [{shown}]");
            check(wc.GetInt("earthRiverWidth") == 500 && !wc.GetBool("earthCanals", true) && wc.GetString("polarEquatorDistance") == "100048",
                $"EA-0247: other keys and kinds kept for [{shown}]");
            if (text.IndexOfAny(new[] { '\t', '\n', '\u0001' }) >= 0) { controlCases++; if (menuBefore) controlOpens++; }
        }
        // whether the Edit screen reads a raw control character (it is left as it is either way)
        Console.WriteLine($"  EA-0247: the Edit screen's JSON reads {controlOpens} of {controlCases} values with a raw tab, line break or U+0001");

        // the reporter's case: the Edit button crashed before the step, and opens after it
        var reported = new TreeAttribute();
        reported.SetString(key, "56°56'58.6\"N 24°06'18.7\"E");
        check(!MenuOpens(reported, out _), "EA-0247: Google Maps' degrees, minutes and seconds make the Edit button's JSON unreadable without the step (the crash, offline)");
        EarthWorldOptions.MakeMenuReadable(reported, out _);
        check(MenuOpens(reported, out _), "EA-0247: and readable after it");

        // another mod's string is not Earth's to rewrite
        var foreign = new TreeAttribute();
        foreign.SetString("otherModNote", "a \"quoted\" note");
        check(EarthWorldOptions.MakeMenuReadable(foreign, out var foreignKept).Count == 0 && foreignKept.Count == 0 && foreign.GetString("otherModNote") == "a \"quoted\" note",
            "EA-0247: another mod's key is left as it is");
        check(EarthWorldOptions.MakeMenuReadable(null, out _).Count == 0, "EA-0247: no world configuration, nothing to do");
    }

    /// <summary>How Earth reads a value: the Start coordinates through Core.Coordinates, a number setting as a number, else
    /// "word" (no word setting accepts a value with ", \, ″ or /: unrecognised, the fallback).</summary>
    static string Reading(string key, string v)
    {
        if (key == WorldOptions.SpawnCoordinatesKey)
            return Coordinates.TryParse(v, out double la, out double lo, out _) ? $"{BitConverter.DoubleToInt64Bits(la):X}/{BitConverter.DoubleToInt64Bits(lo):X}" : "unreadable";
        if (double.TryParse((v ?? "").Trim().TrimEnd('%').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) return "number " + BitConverter.DoubleToInt64Bits(x).ToString("X");
        string w = (v ?? "").Trim().ToLowerInvariant();
        return w.IndexOfAny(new[] { '"', '\\', '″', '/' }) >= 0 ? "unrecognised word" : "word " + w;
    }

    /// <summary>What the Modify world screen does with the save's configuration (WorldConfig.loadFromSavegame).</summary>
    static bool MenuOpens(ITreeAttribute wc, out string why)
    {
        try { JToken.Parse(wc.ToJsonToken()); why = null; return true; }
        catch (Exception e) { why = e.GetType().Name + ": " + e.Message.Split('\n')[0]; return false; }
    }
}
