using EarthMap;

// SelfTestPlacesTests <root>: the probe's effective places (config empty or absent) read from tests/SelfTestProbe/places.txt
// equal EarthMapConfig's in-code SelfTest.Places at baseline/su-0013-20 (354b2a49), in order; a config that names places
// keeps them; and two planted faults (a place dropped, two swapped) are caught by the same comparison. Exit 0 when all pass.
string root = args.Length > 0 ? args[0] : ".";
string[] baseList = { "spawn", "treasurehunter", "village", "45.83,6.86", "52.37,4.9", "31.5,35.5", "65.85,-168.4", "72.5,-38.5",
    "27.99,86.93", "25.3,55.0", "29.8,27.0", "42.0,51.0", "61.1,6.5", "jumpline", "-85.5,20.0", "-3.1,-60.0",
    "54.72,17.42", "57.25,23.1", "56.95,23.78", "54.9,20.6" };
string text = File.ReadAllText(Path.Combine(root, "tests", "SelfTestProbe", "places.txt"));
int fails = 0;
void Check(string what, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
bool Same(string[] a, string[] b) => a.SequenceEqual(b, StringComparer.Ordinal);

Check("places.txt holds the base's 20 places in order (config empty)", Same(SelfTestPlaces.Effective(Array.Empty<string>(), text), baseList));
Check("places.txt used when the config has no list (null)", Same(SelfTestPlaces.Effective(null, text), baseList));
Check("a config that names places keeps them", Same(SelfTestPlaces.Effective(new[] { "spawn", "52.37,4.9" }, text), new[] { "spawn", "52.37,4.9" }));
var dropped = baseList.Where((_, i) => i != 7).ToArray();
Check("planted fault caught: a place dropped", !Same(dropped, baseList));
var swapped = (string[])baseList.Clone(); (swapped[3], swapped[4]) = (swapped[4], swapped[3]);
Check("planted fault caught: two places swapped", !Same(swapped, baseList));
var droppedText = string.Join("\n", text.Split('\n').Where(l => l.Trim() != "jumpline"));
Check("planted fault caught through places.txt: a line removed", !Same(SelfTestPlaces.Effective(null, droppedText), baseList));
Console.WriteLine(fails == 0 ? "PASS self-test places" : fails + " check(s) failed");
return fails == 0 ? 0 : 1;
