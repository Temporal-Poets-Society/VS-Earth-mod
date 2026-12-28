using System.Runtime.CompilerServices;
using EarthMap;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>
/// (EA-0388) Flocks' birds only spawn where animals live as around 1318 (<see cref="FlocksOnlySpawn"/>). The text below is our own:
/// the fields and values that decide about flocks in the species files of Flocks 0.22.3, read on 19 December 2026, in the same loose
/// JSON (comments, names without quotes). Nothing of the mod is here or run.
/// </summary>
static class FlocksChecks
{
    static readonly Dictionary<string, string> Files = new()
    {
        ["crane"] = "{\n\t// passes over only, off in the mod\n\tcode: \"crane\",\n\tspringStart: 0.02, autumnStart: 0.55,\n\tmaxFlocksPerDay: 0, countMin: 7\n}",
        ["crow"] = "{ code: \"crow\", yearRound: true, hours: [6, 8, 17.5, 19.5], maxFlocksPerDay: 1.5, landedEntity: \"flocks:crow\", habitat: \"ground\", arriveInFlocks: false }",
        ["eagle"] = "{ code: \"eagle\", maxFlocksPerDay: 0, landedEntity: \"flocks:eagle\", habitat: \"air\", arriveInFlocks: false }",
        ["goose"] = "{\n\tcode: \"goose\", // a migrant\n\tspringStart: 0.03, springEnd: 0.22, autumnStart: 0.62, autumnEnd: 0.85,\n\tmaxFlocksPerDay: 3,\n\tlandedEntity: \"flocks:greylag\",\n\tlandingMin: 7, landingMax: 12\n}",
        ["gull"] = "{ code: \"gull\", yearRound: true, maxFlocksPerDay: 3, landedEntity: \"flocks:gull\", habitat: \"sea\", arriveInFlocks: false, minLakeSize: 100 }",
        ["heron"] = "{ code: \"heron\", springStart: 0.0, springEnd: 0.12, autumnStart: 0.9, autumnEnd: 0.98, maxFlocksPerDay: 0.5, landedEntity: \"flocks:heron\", habitat: \"wade\", arriveInFlocks: false, minLakeSize: 16 }",
        ["mallard"] = "{ code: \"mallard\", springStart: 0.0, springEnd: 0.14, autumnStart: 0.72, autumnEnd: 0.92, maxFlocksPerDay: 2, landedEntity: \"flocks:mallard\", landingMin: 4, landingMax: 10, minLakeSize: 25 }",
        ["owl"] = "{ code: \"owl\", yearRound: true, maxFlocksPerDay: 0, landedEntity: \"flocks:owl\", habitat: \"wood\", arriveInFlocks: false }",
    };

    /// <summary>What the mod reads from a file, with its defaults for what the file leaves out.</summary>
    sealed class Bird
    {
        public string Code, LandedEntity, Habitat = "water";
        public bool YearRound, ArriveInFlocks = true;
        public float MaxFlocksPerDay = 2, SpringStart = .05f, AutumnStart = .55f;
        public int LandingMin = 7, MinLakeSize;
    }

    static Bird Read(string json) => JsonConvert.DeserializeObject<Bird>(json);

    /// <summary>The file as Earth leaves it, read as the mod reads it.</summary>
    static Bird Changed(string json, out bool known, out bool moved)
    {
        var bird = JObject.Parse(json);
        known = FlocksOnlySpawn.NoFlocks(bird);
        moved = FlocksOnlySpawn.SeasonFromSpring(bird);
        return Read(bird.ToString());
    }

    public static void Run(Action<bool, string> check)
    {
        var before = Files.ToDictionary(f => f.Key, f => Read(f.Value));
        // the text stands for the mod: its flocks and its seasons are on in it
        check(string.Join(" ", before.Where(b => b.Value.MaxFlocksPerDay > 0).Select(b => b.Key)) == "crow goose gull heron mallard", "Flocks: five birds pass over");
        check(string.Join(" ", before.Where(b => b.Value.ArriveInFlocks && b.Value.LandedEntity != null).Select(b => b.Key)) == "goose mallard", "Flocks: geese and mallards fly in to land");
        check(string.Join(" ", before.Where(b => !b.Value.YearRound && b.Value.LandedEntity != null && b.Value.Habitat != "air").Select(b => b.Key)) == "goose heron mallard", "Flocks: geese, herons and mallards leave in autumn");
        foreach (var (name, text) in Files)
        {
            var was = before[name];
            var now = Changed(text, out bool known, out bool moved);
            check(known, name + ": the mod's field is known");
            check(now.MaxFlocksPerDay == 0 && !now.ArriveInFlocks, name + " has no flocks but those that spawn");
            check(now.Code == name && now.LandedEntity == was.LandedEntity && now.Habitat == was.Habitat && now.YearRound == was.YearRound
                && now.LandingMin == was.LandingMin && now.MinLakeSize == was.MinLakeSize, name + " is otherwise as the mod has it");
            check(moved == name is "goose" or "mallard" or "heron", name + (moved ? "'s season is moved" : "'s season is left"));
            float by = moved ? (float)FlocksOnlySpawn.SpringBegins : 0;
            check(Math.Abs(now.SpringStart - was.SpringStart - by) < 1e-5 && Math.Abs(now.AutumnStart - was.AutumnStart - by) < 1e-5, name + " comes and goes " + by + " of a year later");
        }
        // days of the game's year of 12 equal months, at 45 degrees, where the mod moves its seasons by nothing
        var goose = Changed(Files["goose"], out _, out _);
        check(goose.SpringStart * 12 is > 2.9f and < 3.1f && goose.AutumnStart * 12 is > 9.9f and < 10.1f, "geese are there from about 1 April to 1 November");
        // numbers of another version may be its own correction; and a file is never moved twice
        Changed("{ code: \"goose\", springStart: 0.25, autumnStart: 0.84, maxFlocksPerDay: 3 }", out _, out bool corrected);
        Changed("{ code: \"goose\", maxFlocksPerDay: 3 }", out _, out bool absent);
        var twice = JObject.Parse(Files["goose"]);
        check(!corrected && !absent && FlocksOnlySpawn.SeasonFromSpring(twice) && !FlocksOnlySpawn.SeasonFromSpring(twice), "only the numbers of 0.22.3 are moved, and once");
        // a later bird that leaves the fields out has the mod's defaults, with flocks
        check(Read("{ code: \"swan\" }").MaxFlocksPerDay > 0 && Changed("{ code: \"swan\" }", out bool swan, out _) is { MaxFlocksPerDay: 0, ArriveInFlocks: false, YearRound: false } && !swan,
            "a bird without the fields has no flocks either, and the file is called unknown");
        // after the game's JSON patches (ModJsonPatchLoader, 0.05), before Flocks reads its files (a mod system's default, 0.1)
        double order = ((EarthFaunaSystem)RuntimeHelpers.GetUninitializedObject(typeof(EarthFaunaSystem))).ExecuteOrder();
        check(order > .05 && order < .1, "Earth's change comes between the patches and Flocks: " + order);
    }
}
