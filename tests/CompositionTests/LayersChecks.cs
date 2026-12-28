// (SU-0013 O2, before O2-8: target.md 15.4) an `as EarthOreLayers` cast would turn a second implementer of ILayers into a silent "ore layers off".
using EarthMap;

static partial class Checks
{
    internal static void LayersScan()
    {
        var assembly = typeof(EarthWorldGen).Assembly;
        var iface = assembly.GetType("EarthMap.GeologySession+ILayers");
        bool baseRun = Environment.GetEnvironmentVariable("EARTH_LAYERS_EXPECT") == "absent";
        Console.WriteLine("  layers scan mode: " + (baseRun ? "base (EARTH_LAYERS_EXPECT=absent)" : "required present (O2-8 onward)"));
        Check(baseRun ? iface == null : iface != null, baseRun
            ? "the base's reproduction: GeologySession.ILayers is absent (EARTH_LAYERS_EXPECT=absent)"
            : "GeologySession.ILayers is in this build (a run on the base sets EARTH_LAYERS_EXPECT=absent)");
        if (iface is null)
        {
            Console.WriteLine("  layers scan: GeologySession.ILayers absent (0 implementers checked)");
            return;
        }

        Check(iface.IsInterface, "GeologySession.ILayers is an interface");
        Check(!iface.IsVisible, "GeologySession.ILayers is not visible outside EarthMap.dll");
        var implementers = assembly.GetTypes().Where(t => t != iface && iface.IsAssignableFrom(t))
            .Select(t => t.FullName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Check(implementers.SequenceEqual(new[] { "EarthMap.EarthOreLayers" }),
            $"GeologySession.ILayers implemented only by EarthMap.EarthOreLayers (found [{string.Join(", ", implementers)}])");
        Check(assembly.GetType("EarthMap.EarthOreLayers").IsSealed, "EarthMap.EarthOreLayers is sealed");
        Console.WriteLine($"  layers scan: GeologySession.ILayers implemented only by EarthMap.EarthOreLayers ({implementers.Count} implementers checked)");
    }
}
