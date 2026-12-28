using EarthMap.Core;

// Decision 0119, EA-0244: real bauxite is the deposit catalogue's bauxite bodies (Core.RealBauxite, bauxite-rules-v1.json),
// planned at the world's scale as the ore maps plan them (OreDepositPlan) and laid into whatever ground lies there.
static partial class Program
{
    static RealBauxite LoadBauxite() => new(File.ReadAllText(Path.Combine(root, "assets/earth/config/bauxite-rules-v1.json")));

    /// <summary>The rules' catalogue, as the game reads it (every file of its folder, by name), with only its bauxite bodies left.</summary>
    static OreDepositCatalog BauxiteCatalog(RealBauxite b)
    {
        var cat = new OreDepositCatalog();
        string folder = Path.Combine(root, "assets", "earth", OreDepositCatalog.FolderFor(b.Catalogue));
        foreach (string f in Directory.GetFiles(folder, "*.json").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
            cat.AddFile("earth:" + OreDepositCatalog.FolderFor(b.Catalogue) + Path.GetFileName(f), File.ReadAllText(f));
        b.KeepBauxite(cat);
        return cat;
    }

    /// <summary>A world whose Earth starts at x 0 with <paramref name="h"/> metres per block, as the ore deposit tests lay it out.</summary>
    static OreScale BauxiteScale(double h)
    {
        double bpd = OreScale.MetresPerDegree / h;
        return new OreScale(0, 360 * bpd, 0, 90 * bpd, bpd, -169.25, DepthCurve.Fit(20, 4000, 110));
    }

    /// <summary>A column of ground from y 200 down to y 1: counts what a body lays and how deep.</summary>
    sealed class BauxiteColumn : IOreColumn
    {
        public int Top => 200;
        public int Floor => 1;
        public long Placed;
        public int Shallowest = int.MaxValue, Deepest;
        public bool Allows(OreDepositCatalog.Ore ore, int depth, OreWhere where) => depth >= 0 && Top - depth > Floor;
        public bool Place(OreDepositCatalog.Ore ore, int depth, int tier, double roll, OreWhere where)
        {
            if (!Allows(ore, depth, where)) return false;
            Placed++; Shallowest = Math.Min(Shallowest, depth); Deepest = Math.Max(Deepest, depth);
            return true;
        }
    }

    static void BauxiteRules()
    {
        var b = LoadBauxite();
        Check(b.Version == 1 && RealBauxite.RulesVersion == 1 && b.Catalogue == 1 && b.Code == "earth-bauxite", "bauxite rules v1 load: catalogue v1's earth-bauxite bodies");
        bool Refused(string json) { try { _ = new RealBauxite(json); return false; } catch (FormatException) { return true; } }
        Check(Refused("{\"version\": 2, \"catalogue\": 1, \"code\": \"earth-bauxite\"}") && Refused("{\"version\": 1, \"code\": \"earth-bauxite\"}")
            && Refused("{\"version\": 1, \"catalogue\": 1}"), "rules of an unknown version, or without a catalogue or a code, are refused");
        var cat = BauxiteCatalog(b);
        Check(cat.Deposits.Count == 43 && cat.Areas.Count == 0 && cat.Deposits.All(d => d.Ores.All(o => o.Code == "earth-bauxite")),
            $"the catalogue's 43 bauxite bodies, nothing else ({cat.Deposits.Count} bodies, {cat.Areas.Count} areas)");
        foreach (double h in new[] { 100.0, 10.0 })
        {
            var plan = new OreDepositPlan(cat, BauxiteScale(h), 1234 ^ RealBauxite.SeedSalt, 1);
            Check(plan.OffRing.Count == 0, $"1:{h:0}: no body near the world's seam");
            // a body lays about its real volume over the world's block volume, near the surface for the blankets
            foreach (string name in new[] { "Weipa (Andoom-East Weipa)", "Sangaredi (CBG)", "Jamaica Manchester plateau", "Darling Range (Huntly-Willowdale)",
                "Les Baux", "Parnassos-Giona", "Trombetas (MRN plateaux)", "North Urals bauxite (SUBR)" })
            {
                var body = plan.Bodies.First(x => x.D.Name == name);
                plan.TryEnsure(body);
                var col = new BauxiteColumn();
                for (int z = body.MinZ; z <= body.MaxZ; z++)
                    for (int x = body.MinX; x <= body.MaxX; x++)
                        plan.PlaceBody(body, x, z, col);
                Info($"1:{h:0} {name}: {col.Placed} blocks (expected {body.Target:0}) over {body.MaxX - body.MinX + 1} x {body.MaxZ - body.MinZ + 1} columns, {col.Shallowest}-{col.Deepest} blocks down");
                Check(col.Placed > 0 && Math.Abs(col.Placed - body.Target) <= Math.Max(3, .25 * body.Target), $"1:{h:0} {name}: its volume is laid ({col.Placed} of {body.Target:0})");
                if (body.D.Shape == OreDepositCatalog.Shape.Blanket && body.D.TopM <= 10)
                    Check(col.Shallowest <= 2, $"1:{h:0} {name}: a near-surface blanket starts under the top block ({col.Shallowest})");
            }
            // places with bauxite have a body; places without have none within 20 km
            var scale = BauxiteScale(h);
            int R(double km) => (int)Math.Ceiling(km * 1000 / h);
            bool Near(double lat, double lon, double km)
            {
                int x = (int)scale.XOf(lon), z = (int)scale.ZOf(lat), r = R(km);
                return plan.BodiesNear(x - r, z - r, x + r, z + r).Any();
            }
            foreach (var (name, lat, lon) in new[] { ("Weipa", -12.65, 141.9), ("Sangaredi", 11.13, -13.83), ("Mandeville, Jamaica", 18.05, -77.5), ("Les Baux", 43.74, 4.8) })
                Check(Near(lat, lon, 2), $"1:{h:0} {name}: a bauxite body there");
            foreach (var (name, lat, lon) in new[] { ("Freiberg", 50.92, 13.34), ("Troodos", 34.93, 32.87), ("Lefkara, Cyprus", 34.87, 33.30), ("Johannesburg", -26.2, 28.04),
                ("Grand Combin", 45.89, 7.24), ("Quito", -0.18, -78.47) })
                Check(!Near(lat, lon, 20), $"1:{h:0} {name}: no bauxite within 20 km");
        }
    }
}
