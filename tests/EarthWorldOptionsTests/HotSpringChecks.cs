using System;
using System.Linq;
using EarthMap.Core;

/// <summary>(EA-0454) No hot spring where only a wrong OpenStreetMap tag has one: from Iraq to Tunisia by geothermal rules 4,
/// in the other lands by rules 5, which also have Wikidata's springs. The worlds of rules 3 and 4 keep their lists.</summary>
static class HotSpringChecks
{
    public static void Run(Action<bool, string> check)
    {
        int Near(double lat, double lon, double km, int rules) => Geothermal.SpringsBetween(lat - km / 111, lat + km / 111, rules)
            .Count(s => Math.Abs(s.Lon - lon) * Math.Cos(lat * Math.PI / 180) * 111 < km);
        foreach (var (name, lat, lon) in new[] { ("Cairo", 30.05, 31.24), ("Baghdad", 33.31, 44.37), ("Mosul", 36.36, 43.20), ("Aleppo", 36.20, 37.13), ("Tripoli", 32.89, 13.19), ("the oil fields of Sirte", 28.85, 19.82) })
        {
            int was = Near(lat, lon, 60, 3), now = Near(lat, lon, 60, 4);
            Console.WriteLine($"hot springs within 60 km of {name}: {was} by rules 3, {now} by rules 4");
            check(now == 0, $"no hot spring round {name} ({now})");
        }
        check(Near(30.05, 31.24, 60, 3) > 15 && Near(33.31, 44.37, 60, 3) > 50, "a world of rules 3 keeps its list");
        // real ones in the same lands: Butya by Dohuk, Trozza and El Ain Skhouna in Tunisia, Bahariya in Egypt, Ma'in in Jordan
        foreach (var (lat, lon) in new[] { (36.94, 42.99), (35.592, 9.631), (33.09, 9.77), (27.056, 27.931), (31.61, 35.61) })
            check(Near(lat, lon, 3, 4) > 0, $"the hot spring at {lat} {lon} stays");
        foreach (var (name, lat, lon) in new[] { ("Yellowstone", 44.46, -110.83), ("Geysir", 64.31, -20.30), ("Beppu", 33.28, 131.50), ("Budapest", 47.50, 19.05), ("Saturnia", 42.65, 11.51) })
            check(Near(lat, lon, 60, 4) == Near(lat, lon, 60, 3) && Near(lat, lon, 60, 4) > 0, $"{name} keeps its springs");
        foreach (var (name, lat, lon) in new[] { ("Casablanca", 33.57, -7.60), ("Taizz", 13.58, 44.02), ("Luanda", -8.84, 13.23), ("Kyiv", 50.45, 30.50), ("Yasothon", 15.72, 103.98), ("the oil pads of Muravlenko", 63.83, 73.63) })
            check(Near(lat, lon, 60, 4) > 0 && Near(lat, lon, 60, 5) == 0, $"no hot spring round {name} by rules 5 ({Near(lat, lon, 60, 4)} by rules 4)");
        // Yellowstone's bare points stay with the lands that the lists vouch for; Budapest's Lukacs baths and Kamchatka by the lists and the volcanoes
        foreach (var (name, lat, lon) in new[] { ("Yellowstone", 44.46, -110.83), ("Geysir", 64.31, -20.30), ("Beppu", 33.28, 131.50), ("Budapest", 47.50, 19.05), ("Saturnia", 42.65, 11.51), ("Kamchatka", 54.43, 160.14), ("El Tatio", -22.33, -68.01), ("the bare row in the Andes", -22.445, -67.037) })
            check(Near(lat, lon, 60, 5) >= Near(lat, lon, 60, 4) && Near(lat, lon, 60, 4) > 0, $"{name} keeps its springs by rules 5");
        check(Near(29.842, 31.334, 1, 4) == 0 && Near(29.842, 31.334, 1, 5) == 1, "rules 5 have Helwan");
        var by = Enumerable.Range(3, 3).ToDictionary(r => r, r => Geothermal.SpringsBetween(-90, 90, r).ToHashSet());
        Console.WriteLine($"hot springs of the world: {by[3].Count} by rules 3, {by[4].Count} by rules 4, {by[5].Count} by rules 5");
        check(by[3].Count == 5521 && by[4].Count == 3890, $"the worlds of rules 3 and 4 keep their lists ({by[3].Count}, {by[4].Count})");
        check(by[3].Union(by[5]).Count() == Geothermal.SpringCount && by[3].Union(by[5]).All(s => s.IsSpring), "rules 3 have the whole list but Wikidata's");
        check(by[3].Count > by[4].Count && by[3].Except(by[4]).All(s => s.Lat is > 19.4 and < 37.5 && s.Lon is > 7.4 and < 48.7) && by[4].IsSubsetOf(by[3]), "by rules 4 only the lands from Iraq to Tunisia lose any");
        check(Geothermal.SpringsBetween(-90, 90, 6).ToHashSet().SetEquals(by[5]), "rules 6 have the springs of rules 5");
        check(!by[5].Overlaps(by[3].Except(by[4])) && by[4].Except(by[5]).Any() && by[5].Except(by[4]).All(s => !by[3].Contains(s)), "rules 5 bring back none that rules 4 left out");
    }
}
