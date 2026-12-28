using EarthMap.Core;

// Where the ore ends: columns that cannot hold it, the rock floor, ores without a kind, amounts beyond the most, and the jump line.
static partial class Program
{
    /// <summary>The ore of a known field, and what the pick reads of it, column by column; the rock floor lies this deep.</summary>
    static (double Ore, double Read, int FullWithoutRock) FieldAndPick(RealOrePlan plan, KnownFields.Field f, IRockBelow rock, int floor, Func<double, double, bool> bare)
    {
        var above = new Ground { Land = rock.IsLand, Right = (k, x, z, d) => d < floor && rock.IsRight(k, x, z, d) }; double ore = 0, read = 0; int wrong = 0;
        for (int cx = TestWorld.ChunkOf(f.X - f.Edge) - 1; cx <= TestWorld.ChunkOf(f.X + f.Edge) + 1; cx++)
            for (int cz = TestWorld.ChunkOf(f.Z - f.Edge) - 1; cz <= TestWorld.ChunkOf(f.Z + f.Edge) + 1; cz++)
            {
                ore += TestWorld.OreIn(plan, cx, cz, above, plan.Reaching(cx, cz, rock))[0];
                for (int i = 0; i < 64; i++)
                {
                    double x = cx * 32 + i % 8 * 4 + 2.5, z = cz * 32 + i / 8 * 4 + 2.5; var (full, blocks) = plan.Reading(x, z, rock, floor)[0];
                    read += blocks * 16; if (bare(x, z) && (full, blocks) != (0, 0)) wrong++;
                }
            }
        return (ore, read, wrong);
    }

    static void PickWhereOreEnds()
    {
        var g = TestWorld.Geometry(TestWorld.At100); g.FromGeo(20, 20, out double mx, out double mz); var tin = new[] { Files.Kind("tin-veins") };
        (double Ore, double Read, int Wrong) Tin(IRockBelow rock, int floor = int.MaxValue, Func<double, double, bool> bare = null)
        {
            double ore = 0, read = 0; int wrong = 0;
            for (int n = 0; n < 6; n++) { var plan = TestWorld.Plan(tin, NoChance, EverywhereLikely, TestWorld.Places(new TestWorld.Place(TestWorld.GroupOf(tin[0]), "Mine", 20, 20, 12, 2)), g, 100 + n); var f = TestWorld.AllFields(plan, g, rock).Single(); var r = FieldAndPick(plan, f, rock, floor, bare ?? ((_, _) => false)); ore += r.Ore; read += r.Read; wrong += r.FullWithoutRock; }
            return (ore, read, wrong);
        }
        // the middle has the rock, the ground 15 blocks east of it has none: a third of the field
        var half = Tin(new Ground { Right = (_, x, _, _) => x < mx + 15 }, bare: (x, _) => x >= mx + 15);
        Check(half.Wrong == 0, $"inside a known field the pick reads nothing in a column without right rock ({half.Wrong} columns read something)");
        Check(half.Read / half.Ore is > .8 and < 1.25, $"and {half.Read / half.Ore:0.00} of the ore of a field that rock cuts in two");
        var wet = Tin(new Ground { Land = (x, _) => x < mx + 15 });
        Check(wet.Read / wet.Ore is > .8 and < 1.25, $"a known field goes on below a lake, and the pick reads it there ({wet.Read / wet.Ore:0.00} of the ore)");
        // the world options allow a floor from 96 blocks below the lowest ground; steep bodies 100 deep have less ore near their top than the pick's even share says
        var low = Tin(Ground.AllRight, 60);
        Check(low.Read / low.Ore is > .8 and < 1.25, $"with the rock floor 60 blocks deep the pick reads {low.Read / low.Ore:0.00} of the ore above it ({low.Ore / 6:N0} blocks a place)");
        Check(Tin(Ground.AllRight, 4).Read == 0, "and nothing where the floor lies above the ore");

        var plain = Plain(tin, ManySpots()); var spot = Enumerable.Range(0, 100000).Select(n => (X: 200000.5 + n * 37, Z: 300000.5 + n * 53)).First(p => plain.Spots.MapAt(0, p.X, p.Z) > .5);
        double all = plain.Reading(spot.X, spot.Z, Ground.AllRight)[0].Blocks, above = plain.Reading(spot.X, spot.Z, Ground.AllRight, 34)[0].Blocks;
        Check(above > 0 && above < .6 * all, $"a scattered spot with the floor 34 blocks deep reads {above / all:P0} of one without");
        Check(plain.Reading(spot.X, spot.Z, new Ground { Land = (_, _) => false })[0] == (0, 0), "and nothing in water, where no scattered body begins");
        // a middle with half of its depths right is as full as it gets
        var bands = new Ground { Right = (_, _, _, depth) => depth / 4 % 2 == 0 }; var mixed = OnePlace(tin, g, 20, 20, 12, 2);
        Check(mixed.Reading(mx, mz, bands)[0].Full > .99, "the middle of a place is full, also where its rock is mixed");
    }

    static void EveryOreHasAKind()
    {
        Check(VanillaSpot.NotReplaced(Files.Vanilla, Files.Kinds).Length == 0, "every ore whose deposits are taken out is laid by a kind");
        All(Files.Vanilla.Keys, ore => ore, "an ore without any kind is named before its deposits go", ore => VanillaSpot.NotReplaced(Files.Vanilla, Files.Kinds.Where(k => k.Resource != ore)) is { Length: 1 } gone && gone[0] == ore ? null : "not named");
        var copper = Files.Kinds.Where(k => k.Resource == "copper").ToArray(); Check(copper.Length > 1 && VanillaSpot.NotReplaced(Files.Vanilla, Files.Kinds.Except(copper.Skip(1))).Length == 0, "one kind of copper is enough to lay copper");
    }

    static void NoMoreThanTheMost()
    {
        var shipped = TestWorld.Plan(Files.Kinds, Files.Settings, EverywhereLikely, TestWorld.Places(), TestWorld.Geometry(TestWorld.At100));
        Check(!shipped.Limited.Any(), "Earth's own amounts are all laid in full" + string.Concat(shipped.Limited.Select(k => " " + k)));
        Info($"the fullest: {Enumerable.Range(0, shipped.Kinds.Length).Max(k => shipped.Spots.BlocksAtFull[k] / shipped.ScatteredMean[k]):0.0} scattered bodies a chunk, {Enumerable.Range(0, shipped.Kinds.Length).Max(k => FileAmount(System.Text.Json.Nodes.JsonNode.Parse(Files.Settings), shipped.Kinds[k].Name, 3) / shipped.KnownMean[k]):N0} bodies at a world-class place");

        var kind = Files.Kind("emerald-veins"); string much = ManySpots(("amounts.scattered", 1e6)); var plan = Plain(new[] { kind }, much);
        Check(plan.Limited.SequenceEqual(new[] { kind.Name }), "a scattered amount beyond the most is named");
        var many = Plain(new[] { kind }, much); var draw = new Random(4); double read = 0, ore = 0; int seen = 0;
        while (seen < 40)
        {
            int cx = draw.Next(3000, 90000), cz = draw.Next(3000, 50000); if (many.Spots.MapAt(0, cx * 32 + 16, cz * 32 + 16) < .2) continue;
            seen++; ore += many.Reaching(cx, cz, Ground.AllRight).Where(b => TestWorld.ChunkOf(b.X) == cx && TestWorld.ChunkOf(b.Z) == cz).Count() * many.ScatteredMean[0]; read += many.Reading(cx * 32 + 16.5, cz * 32 + 16.5, Ground.AllRight)[0].Blocks * 1024;
        }
        Check(read / ore is > .9 and < 1.1, $"and the pick reads {read / ore:0.00} of what is laid then");
        var g = TestWorld.Geometry(TestWorld.At10); var place = OnePlace(new[] { kind }, g, 20, 20, 12, 3, "Mine", Files.SettingsWith(("amounts.known.worldClass", 1e12))); var f = TestWorld.AllFields(place, g, Ground.AllRight).Single();
        Check(place.Limited.Any() && f.Blocks <= f.Bodies * place.KnownMean[0] * 1.001, $"a known place holds no more than its {f.Bodies:N0} bodies, and the pick reads that ({f.Blocks:N0} blocks)");
    }

    static void KnownAcrossTheLine()
    {
        const int Start = 1024, Ring = 256 * 1566; const double Cut = -169.25; var tin = new[] { Files.Kind("tin-veins") };
        var ring = new EarthGeometry { RingStart = Start, RingLength = Ring, Wraps = true, Gutter = 0, EquatorZ = 90 * TestWorld.At100, BlocksPerDegreeZ = TestWorld.At100, SeamLon0 = Cut };
        static (int, double, double, int) Name(RealOreBody b, int by) => (b.Kind, Math.Round(b.X + by, 3), Math.Round(b.Z, 3), b.Top);
        foreach (var (where, lon, rightEast) in new[] { ("just west of the jump line", Cut - .01, (bool?)null), ("just east of it", Cut + .01, null), ("west of it, with its rock only east of it", Cut - .05, true), ("east of it, with its rock only west of it", Cut + .05, false) })
        {
            int outside = 0; bool InRing(double x) { if (x < Start || x >= Start + Ring) Interlocked.Increment(ref outside); return true; }
            var rock = new Ground { Land = (x, _) => InRing(x), Right = (_, x, _, _) => InRing(x) && (rightEast == null || rightEast == x < Start + Ring / 2) };
            var plan = TestWorld.Plan(tin, NoChance, EverywhereLikely, TestWorld.Places(new TestWorld.Place(TestWorld.GroupOf(tin[0]), "Mine", 20, lon, 12, 3)), ring);
            ring.FromGeo(20, lon, out _, out double z0); int end = (Start + Ring) / 32, row = TestWorld.ChunkOf(z0), west = 0, east = 0, missed = 0; bool repeats = true; double read = 0; var bodies = new HashSet<(int, double, double, int)>();
            for (int x = end - 16; x < end + 16; x++)
                for (int z = row - 16; z <= row + 16; z++)
                {
                    var here = plan.Reaching(x, z, rock); var names = here.Select(b => Name(b, 0)).ToHashSet(); bodies.UnionWith(names); if (x < end) west += here.Count; else east += here.Count;
                    if (!names.SetEquals(plan.Reaching(x - Ring / 32, z, rock).Select(b => Name(b, Ring)))) repeats = false;
                    foreach (var b in plan.Reaching(x - 1, z, rock)) if (b.Crosses(x * 32, z * 32, x * 32 + 31, z * 32 + 31) && !names.Contains(Name(b, 0))) missed++;
                    read += plan.Reading(x * 32 + 16.5, z * 32 + 16.5, rock)[0].Blocks * 1024;
                }
            double amount = FileAmount(System.Text.Json.Nodes.JsonNode.Parse(Files.Settings), "tin-veins", 3);
            Check(repeats && missed == 0 && west > 0 && east > 0 && bodies.Count == (int)Math.Round(amount / plan.KnownMean[0]), $"a known place {where} is whole: {bodies.Count} bodies, {west} and {east} times named west and east ({missed} cut)");
            Check(outside == 0, $"and its rock is asked for within the ring ({outside} questions outside)");
            if (rightEast == null) Check(read / amount is > .75 and < 1.25, $"and the pick reads {read / amount:0.00} of it over both sides");
        }
    }
}
