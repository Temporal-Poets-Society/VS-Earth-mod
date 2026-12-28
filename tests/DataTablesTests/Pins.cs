using System.Reflection;
using System.Security.Cryptography;

// Literal pins and boundary answers keep the public selectors and matchers measurable through a built assembly.
static class Pins
{
    sealed record Pin(int Version, string Name, long Bytes, string Sha);
    sealed record Matcher(int VersionPosition);
    sealed record Owner(string Name, Pin[] Files, string[] Selectors, (int Input, int Pin)[] Boundaries, Matcher[] Matchers);

    static readonly (int, int)[] Five =
    {
        (int.MinValue, 0), (-1, 0), (0, 0), (1, 0), (2, 1), (3, 2), (4, 3), (5, 4), (6, 4), (int.MaxValue, 4),
    };
    static readonly (int, int)[] Four =
    {
        (int.MinValue, 0), (-1, 0), (0, 0), (1, 0), (2, 1), (3, 2), (4, 3), (5, 3), (int.MaxValue, 3),
    };
    static readonly (int, int)[] Two =
    {
        (int.MinValue, 0), (-1, 0), (0, 0), (1, 0), (2, 1), (3, 1), (int.MaxValue, 1),
    };
    static readonly Owner[] Owners =
    {
        new("LakeOutlineData", new Pin[]
        {
            new(1, "lakes-glo90-1.bin", 58_106_553, "8f0075ac42d15589682333a500a20a63bfb7bdacfceec9ea52ad2d9979236384"),
            new(2, "lakes-glo90-2.bin", 57_734_593, "51e2a4b63a6a42343a50c77a5bc9a15dfda1f7e97d5e3e96cadf17ed130f53d6"),
            new(3, "lakes-glo90-3.bin", 57_742_609, "ea3d4cd1b690192fe9613cf9ccafbf4bc4f15413bcb68b88b9bac3ffa18d163c"),
            new(4, "lakes-glo90-4.bin", 56_791_888, "269f85a763de2b3c443657f18f7bbbc5a01939462bef08a584ec2372d87c9795"),
            new(5, "lakes-glo90-5.bin", 57_108_482, "d877a5393b3862eb3767e57cfefb33ec59850ab323acbfde00ad77b7e39722e0"),
        }, new[] { "FileNameFor", "FileBytesFor", "FileSha256For" }, Five, new[] { new Matcher(-1), new Matcher(0) }),
        new("RiverOutlineData", new Pin[]
        {
            new(1, "rivers-outline-glo90-1.bin", 30_314_258, "52a0c79ebc7925ac086a271a1817b144b472b08f34aa28bd8547b1d549f3807b"),
            new(2, "rivers-outline-glo90-2.bin", 30_630_118, "6e10438fa0cdd68f679c2bcc3a443f7d5bdc43b3194cc8627a2ce6a8b820aaf1"),
            new(3, "rivers-outline-glo90-3.bin", 35_782_184, "ed4bb2d57db40175a9cc76731136a62321fa85a6d755fb10e7d27e324bd37e28"),
            new(4, "rivers-outline-glo90-4.bin", 35_694_389, "83b5da9a9f364d5795fcec05bffed761430aa02c4de00c17a7b3b9081b9e1235"),
            new(5, "rivers-outline-glo90-5.bin", 35_947_613, "b83cef11376d21f9eb50f9f5679066d922b1862fca6510c48da8e4d3517ee0c9"),
        }, new[] { "FileName", "FileBytes", "FileSha256" }, new (int, int)[]
        {
            (int.MinValue, -1), (-1, -1), (0, -1), (1, 0), (2, 1), (3, 2), (4, 3), (5, 4), (6, -1), (int.MaxValue, -1),
        }, new[] { new Matcher(0) }),
        new("DamRemovalData", new Pin[]
        {
            new(1, "dams-glo90-1.bin", 4_829_546, "6e50b73c106fc26ad4ac86bd40559ef31943149b936defb5026fba436be1af66"),
            new(2, "dams-glo90-2.bin", 5_142_018, "93180bc47cab9e5fadce7d74ad36c9442bdbb7f91e93a72b548dd0b93cd7061c"),
            new(3, "dams-glo90-3.bin", 6_207_627, "dcc997859742959470eae7dd99993c390fc301e350c2a2d8e6df9e3f06df7299"),
            new(4, "dams-glo90-4.bin", 6_390_099, "7fa16caf2ab023603b30efe7cad753b073b15008c622d392642253c3892b1402"),
        }, new[] { "FileNameFor", "FileBytesFor", "FileSha256For" }, Four, new[] { new Matcher(-1), new Matcher(1) }),
        new("RiverFlowData", new Pin[]
        {
            new(1, "rivers-flow-glo90-1.bin", 93_803_882, "d6cb96dd8d7c60e11b11ea9c97dbdd666fbef25c5db583f94f11a32f0f4f1954"),
            new(2, "rivers-flow-glo90-2.bin", 93_894_092, "0b2585b50f1d1f0c9513b107a40ac14e546d986e981e0fedb7b27e280f08081c"),
        }, new[] { "FileNameFor", "FileBytesFor", "FileSha256For" }, Two, new[] { new Matcher(-1), new Matcher(0) }),
        new("LakeDepthData", new Pin[]
        {
            new(1, "lake-depths-1.bin", 252_261, "81ba668e28ec519dce1fcfd7ff4017795417df6bbb1fd0cfcc4b1c84183575b2"),
            new(2, "lake-depths-2.bin", 319_701, "a63b4e57981aae53922ef88a990265e1d4c69745d6ff779cc0f94f1300e3b5f9"),
        }, new[] { "FileNameFor" }, Two, new[] { new Matcher(-1), new Matcher(0) }),
        new("LakeCourseLevels", new Pin[]
        {
            new(1, "lake-course-levels-1.bin", 291_300, "753e560c09dc47dded6b5ace248c8b56756037d0fe2feee73b67a5157b3fdc77"),
        }, Array.Empty<string>(), Array.Empty<(int, int)>(), new[] { new Matcher(-1) }),
        new("StreamData", new Pin[]
        {
            new(1, "streams-glo90-1.bin", 64_553_844, "37d36799e20ad8d21081c11818a021eb46bd23c60fc836bcf37a6a3afd07c276"),
        }, Array.Empty<string>(), Array.Empty<(int, int)>(), new[] { new Matcher(-1) }),
    };

    const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;

    public static int Run(string dll, string game, string root)
    {
        int failures = 0, tuples = 0, boundaries = 0, matchers = 0, compatibility = 0, found = 0;
        var missing = new List<string>();
        void Check(string label, Action check)
        {
            try { check(); }
            catch (Exception e)
            {
                var inner = Tables.Inner(e);
                Console.WriteLine($"  FAIL pins {label}: {inner.GetType().Name}: {inner.Message}");
                failures++;
            }
        }

        var a = Tables.Load(dll, game);
        string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var stores = (Environment.GetEnvironmentVariable("EARTH_STORE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Concat(new[]
            {
                Path.Combine(appdata, "VintagestoryData", "ModData", "earth", "glo90"),
                Path.Combine(appdata, "VintagestoryData-agentbridge", "ModData", "earth", "glo90"),
                Path.Combine(root, "earthdata"),
            }).ToArray();
        Check("data stores", () => Equal(true, stores.Any(Directory.Exists)));

        foreach (var owner in Owners)
        {
            Type type = null;
            Check(owner.Name + " public API", () =>
            {
                type = a.GetType("EarthMap.Core." + owner.Name, true);
                // Every overload is called below, including the default overload on the other versions' bytes.
                Equal(owner.Matchers.Length, type.GetMethods(PublicStatic).Count(m => m.Name == "IsExpected"));
                foreach (var m in owner.Matchers) MatcherMethod(type, m);
            });
            if (type == null) continue;
            if (owner.Name == "DamRemovalData")
                foreach (var (member, value) in new[] { ("RulesVersion", 1), ("Rules2", 2), ("Rules3", 3), ("Rules4", 4) })
                    Check(owner.Name + "." + member, () => Equal(value, PublicValue(type, member)));

            foreach (var pin in owner.Files)
            {
                tuples++;
                Check(owner.Name + " tuple " + pin.Name, () =>
                {
                    if (owner.Selectors.Length == 3)
                        for (int i = 0; i < 3; i++)
                            Equal(Value(pin, i), Selector(type, owner.Selectors[i], pin.Version));
                    else
                    {
                        string suffix = pin.Version == 1 ? "" : pin.Version.ToString();
                        for (int i = 0; i < 3; i++)
                            Equal(Value(pin, i), PublicValue(type, new[] { "FileName", "FileBytes", "FileSha256" }[i] + suffix));
                        if (owner.Selectors.Length == 1) Equal(pin.Name, Selector(type, "FileNameFor", pin.Version));
                    }
                });
            }
            foreach (var (input, index) in owner.Boundaries)
                for (int i = 0; i < owner.Selectors.Length; i++)
                {
                    int column = i;
                    boundaries++;
                    Check($"{owner.Name}.{owner.Selectors[i]}({input})", () =>
                        Equal(Value(index < 0 ? UnsupportedRiver(input) : owner.Files[index], column), Selector(type, owner.Selectors[column], input)));
                }

            int ownerFound = 0;
            foreach (var pin in owner.Files)
            {
                string path = stores.Select(s => Path.Combine(s, pin.Name)).FirstOrDefault(File.Exists);
                if (path == null) missing.Add(pin.Name);
                else { ownerFound++; found++; }
                Check(owner.Name + " file " + pin.Name, () => TestFile(owner, type, pin, path));
            }
            Check(owner.Name + " real file coverage", () => Equal(true, ownerFound > 0));
        }

        Console.WriteLine("pins missing files: " + (missing.Count == 0 ? "none" : string.Join(", ", missing)));
        Console.WriteLine($"pins: {tuples} tuples, {boundaries} boundaries, {matchers} matcher cases, {compatibility} compatibility cases, {found} files found ({Owners.Length} owners)");
        Console.WriteLine(failures == 0 ? "PASS pins" : $"FAIL pins: {failures} check(s)");
        return failures;

        // Only this tuple's file is held; truncated bytes are released before the full-length mutation is tested.
        void TestFile(Owner owner, Type type, Pin pin, string path)
        {
            byte[] bytes = path == null ? null : File.ReadAllBytes(path);
            Inputs(null, "null");
            if (bytes != null)
            {
                Equal(pin.Bytes, (long)bytes.Length);
                Equal(pin.Sha, Sha(bytes));
                Inputs(bytes, "real");
                if (owner.Name is "LakeDepthData" or "LakeCourseLevels") Compatibility(type, pin, bytes);
            }
            byte[] shortBytes = bytes == null ? new byte[checked((int)pin.Bytes - 1)] : bytes.AsSpan(0, bytes.Length - 1).ToArray();
            Inputs(shortBytes, "length-1");
            shortBytes = null;
            bytes ??= new byte[checked((int)pin.Bytes)];
            if (path != null) bytes[^1] ^= 1;
            Inputs(bytes, path == null ? "zero-filled" : "flipped byte");

            void Inputs(byte[] data, string label)
            {
                string sha = data == null ? null : Sha(data);
                foreach (var matcher in owner.Matchers)
                {
                    Match(matcher, pin.Version, matcher.VersionPosition < 0 ? owner.Files[0] : pin);
                    if (matcher.VersionPosition >= 0)
                        foreach (int v in new[] { 0, 6, -1 })
                        {
                            // Unsupported versions keep the source's clamp, or RiverOutlineData's -1/empty pin.
                            Pin expected = owner.Name == "RiverOutlineData" ? UnsupportedRiver(v) : v == 6 ? owner.Files[^1] : owner.Files[0];
                            Match(matcher, v, expected);
                        }
                }

                void Match(Matcher matcher, int version, Pin expected)
                {
                    matchers++;
                    string signature = matcher.VersionPosition < 0 ? "byte[], out" : matcher.VersionPosition == 0 ? $"{version}, byte[], out" : $"byte[], {version}, out";
                    Check($"{owner.Name}.IsExpected({signature}) {pin.Name} {label}", () =>
                    {
                        string why = data == null ? "missing" : data.LongLength != expected.Bytes ? $"{data.Length:N0} bytes, not {expected.Bytes:N0}"
                            : sha != expected.Sha ? "SHA-256 " + sha + ", not " + expected.Sha : null;
                        object[] arguments = matcher.VersionPosition < 0 ? new object[] { data, null }
                            : matcher.VersionPosition == 0 ? new object[] { version, data, null } : new object[] { data, version, null };
                        Equal(why == null, MatcherMethod(type, matcher).Invoke(null, arguments));
                        Equal(why, arguments[^1]);
                    });
                }
            }
        }

        void Compatibility(Type type, Pin pin, byte[] bytes)
        {
            object instance = (type.GetMethod("Read", PublicStatic, null, new[] { typeof(byte[]) }, null)
                ?? throw new MissingMethodException(type.FullName, "Read(byte[])")).Invoke(null, new object[] { bytes });
            long length = (long)type.GetProperty("LakesLength").GetValue(instance);
            byte[] sha = (byte[])type.GetProperty("LakesSha256").GetValue(instance);
            var lakeType = a.GetType("EarthMap.Core.LakeOutlineData", true);
            var madeFor = lakeType.GetMethod("MadeFor", PublicStatic, null, new[] { typeof(int), typeof(long), typeof(byte[]) }, null)
                ?? throw new MissingMethodException("EarthMap.Core.LakeOutlineData", "MadeFor(int, long, byte[])");
            const string method = "LakeOutlineData.MadeFor(int, long, byte[])";
            Console.WriteLine($"pins compatibility {pin.Name}: {method}");
            // These three files' literal answers are false at -1..4 and true at 5..6.
            bool[] answers = { false, false, false, false, false, false, true, true };
            for (int version = -1; version <= 6; version++)
            {
                int v = version;
                compatibility++;
                Check($"{type.Name} {pin.Name} {method}({v})", () =>
                {
                    bool got = (bool)madeFor.Invoke(null, new object[] { v, length, sha });
                    Equal(answers[v + 1], got);
                    // This oracle uses only the instance header and the public lake selectors.
                    bool oracle = length == (long)Selector(lakeType, "FileBytesFor", v)
                        && string.Equals(Convert.ToHexString(sha), (string)Selector(lakeType, "FileSha256For", v), StringComparison.OrdinalIgnoreCase);
                    Equal(oracle, got);
                });
            }
        }
    }

    static object Value(Pin pin, int column) => column == 0 ? pin.Name : column == 1 ? pin.Bytes : pin.Sha;

    static Pin UnsupportedRiver(int version) => new(version, version switch
    {
        int.MinValue => "rivers-outline-glo90--2147483648.bin",
        -1 => "rivers-outline-glo90--1.bin",
        0 => "rivers-outline-glo90-0.bin",
        6 => "rivers-outline-glo90-6.bin",
        int.MaxValue => "rivers-outline-glo90-2147483647.bin",
        _ => throw new ArgumentOutOfRangeException(nameof(version)),
    }, -1L, "");

    static object Selector(Type type, string name, int input) =>
        (type.GetMethod(name, PublicStatic, null, new[] { typeof(int) }, null)
            ?? throw new MissingMethodException(type.FullName, name + "(int)")).Invoke(null, new object[] { input });

    static object PublicValue(Type type, string name) => type.GetField(name, PublicStatic) is { } field ? field.GetValue(null)
        : type.GetProperty(name, PublicStatic) is { } property ? property.GetValue(null)
        : throw new MissingMemberException(type.FullName, name);

    static MethodInfo MatcherMethod(Type type, Matcher matcher)
    {
        Type bytes = typeof(byte[]), why = typeof(string).MakeByRefType();
        Type[] signature = matcher.VersionPosition < 0 ? new[] { bytes, why }
            : matcher.VersionPosition == 0 ? new[] { typeof(int), bytes, why } : new[] { bytes, typeof(int), why };
        return type.GetMethod("IsExpected", PublicStatic, null, signature, null)
            ?? throw new MissingMethodException(type.FullName, "IsExpected(" + string.Join(", ", signature.Select(t => t.Name)) + ")");
    }

    static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    static void Equal(object expected, object actual)
    {
        if (!Equals(expected, actual)) throw new InvalidDataException($"expected {Show(expected)}, got {Show(actual)}");
    }

    static string Show(object value) => value == null ? "null" : value is string s ? "\"" + s + "\"" : value.ToString();
}
