using System;
using System.IO;
using System.Linq;

namespace EarthMap
{
    /// <summary>The places the self-test generates: the run's config list, or when it names none the probe's own list
    /// (places.txt, embedded; SU-0013 N, target.md 4.1 row 14). tests/SelfTestPlacesTests compiles this file too.</summary>
    public static class SelfTestPlaces
    {
        public static string[] Effective(string[] configured, string placesText)
            => configured is { Length: > 0 } ? configured : Parse(placesText);

        /// <summary>One place a line, in order; blank lines and # comments skipped.</summary>
        public static string[] Parse(string text)
            => (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).ToArray();

        public static string Embedded()
        {
            using var s = typeof(SelfTestPlaces).Assembly.GetManifestResourceStream("places.txt")
                ?? throw new InvalidOperationException("the self-test probe was built without places.txt");
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
    }
}
