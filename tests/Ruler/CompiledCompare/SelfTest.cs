// Planted end-to-end fixtures for the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).
using System.Diagnostics;
using System.Text;

static class SelfTest
{
    sealed class CaseResult
    {
        public string Name;
        public string Expected;
        public string Got;
        public bool Pass;
    }

    public static int Run(string work)
    {
        TreeBridgeMap.Verify();
        Console.WriteLine("tree bridge IL map: exact old/new signatures accepted, 5 unrelated/signature variants unchanged");
        work = Path.GetFullPath(work);
        if (File.Exists(work)) throw new CompareFailure("selftest work path is a file: " + work);
        if (Directory.Exists(work) && Directory.EnumerateFileSystemEntries(work).Any()) throw new CompareFailure("selftest work directory is not empty: " + work);
        Directory.CreateDirectory(work);
        var baseOrder = new[] { "A.cs", "B.cs", "C.cs", "D.cs", "E.cs", "F.cs", "G.cs" };
        var cases = new[]
        {
            new { Name = "same", Order = baseOrder, Expected = "0 identical" },
            new { Name = "rename", Order = new[] { "A.cs", "B.cs", "Sub/Lit2.cs", "D.cs", "E.cs", "F.cs", "G.cs" }, Expected = "0 debug-paths" },
            new { Name = "reorder-plain", Order = new[] { "Moved/D.cs", "A.cs", "B.cs", "C.cs", "E.cs", "F.cs", "G.cs" }, Expected = "0 debug-paths + compile-order" },
            new { Name = "reorder-partial", Order = new[] { "B.cs", "A.cs", "C.cs", "D.cs", "E.cs", "F.cs", "G.cs" }, Expected = "1 Frag in D" },
            new { Name = "literal", Order = baseOrder, Expected = "1 Lit::Value" },
            new { Name = "resource", Order = baseOrder, Expected = "1 manifest resources" },
            new { Name = "overflow", Order = baseOrder, Expected = "1 Frag::First add.ovf" },
            new { Name = "field-fragments", Order = new[] { "A.cs", "B.cs", "C.cs", "D.cs", "F.cs", "E.cs", "G.cs" }, Expected = "1 Fields order + compile items" },
            new { Name = "attribute", Order = baseOrder, Expected = "1 Lit::Value ObsoleteAttribute" },
            new { Name = "const", Order = baseOrder, Expected = "1 Lit::Text constant blob" },
            new { Name = "debug-only", Order = baseOrder, Expected = "0 debug-paths" },
            new { Name = "typeref-scope", Order = baseOrder, Expected = "1 Use::One RefA/RefB scope" },
            new { Name = "generic-attribute", Order = baseOrder, Expected = "1 Gen + Use::M attributes" },
        };
        var results = new List<CaseResult>();
        string referenceA = BuildReference(work, "RefA");
        string referenceB = BuildReference(work, "RefB");
        string baseFixture = Path.Combine(work, "fixture-base");
        string baseBuild = BuildFixture(CreateFixture(baseFixture, cases[0].Order, "same", referenceA, referenceB), Path.Combine(work, "build-base.log"));
        foreach (var test in cases)
        {
            string got;
            bool pass = false;
            try
            {
                string fixture = Path.Combine(work, "fixture-" + test.Name);
                string candidateBuild = BuildFixture(CreateFixture(fixture, test.Order, test.Name, referenceA, referenceB), Path.Combine(work, "build-" + test.Name + ".log"));
                string inputs = Path.Combine(work, "inputs", test.Name);
                string left = MakeSide(baseBuild, baseFixture, Path.Combine(inputs, "base"));
                string right = MakeSide(candidateBuild, fixture, Path.Combine(inputs, "candidate"));
                string reportPath = Path.Combine(work, "results", test.Name, "report.txt");
                int code = CompiledComparison.Run(left, right, "Fixture.dll", reportPath);
                string report = File.ReadAllText(reportPath);
                string[] compileOrderLines = report.Split('\n').Where(line => line.Contains("compile item order base #", StringComparison.Ordinal)).ToArray();
                string result = report.Split('\n').Last().TrimEnd('\r');
                got = code + " " + result;
                pass = test.Name switch
                {
                    "same" => code == 0 && result == "RESULT identical",
                    "rename" => code == 0 && result == "RESULT explained: debug-paths",
                    "reorder-plain" => code == 0 && result.Contains("debug-paths", StringComparison.Ordinal) && result.Contains("compile-order", StringComparison.Ordinal),
                    "reorder-partial" => code == 1 && report.Contains("partial type Frag: fragment order", StringComparison.Ordinal),
                    "literal" => code == 1 && report.Contains("Lit::Value", StringComparison.Ordinal),
                    "resource" => code == 1 && report.Contains("manifest resource", StringComparison.Ordinal) && report.Contains("Fixture.res2.txt", StringComparison.Ordinal),
                    "overflow" => code == 1 && HasReportLine(report, "UNEXPLAINED", "Frag::First", "add.ovf")
                        && HasReportLine(report, "UNEXPLAINED", "module MVID"),
                    "field-fragments" => code == 1 && HasReportLine(report, "UNEXPLAINED", "type Fields field order")
                        && compileOrderLines.Length == 2 && compileOrderLines.All(line => line.Contains("UNEXPLAINED", StringComparison.Ordinal))
                        && !report.Contains("explained compile-order", StringComparison.Ordinal),
                    "attribute" => code == 1 && HasReportLine(report, "UNEXPLAINED", "Lit::Value", "ObsoleteAttribute"),
                    "const" => code == 1 && HasReportLine(report, "UNEXPLAINED", "type Lit field", "Text", "constant")
                        && !report.Contains("first differing instruction", StringComparison.Ordinal),
                    "debug-only" => code == 0 && result == "RESULT explained: debug-paths"
                        && HasReportLine(report, "explained debug-paths", "PDB document path:")
                        && HasReportLine(report, "explained debug-paths", "module MVID"),
                    "typeref-scope" => code == 1 && HasReportLine(report, "UNEXPLAINED", "Use::One",
                        "[RefA, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]Shared.Thing",
                        "[RefB, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]Shared.Thing")
                        && HasReportLine(report, "UNEXPLAINED", "Use::Two",
                        "[RefA, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]Shared.Thing",
                        "[RefB, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]Shared.Thing"),
                    "generic-attribute" => code == 1 && HasReportLine(report, "UNEXPLAINED", "type Gen`1", "generic 0 T",
                        "MarkAttribute", "0100010000000000", "0100020000000000")
                        && HasReportLine(report, "UNEXPLAINED", "Use::M", "generic 0 U",
                        "MarkAttribute", "0100010000000000", "0100020000000000"),
                    _ => false,
                };
                if (test.Name == "reorder-plain")
                {
                    var before = AssemblyReader.Read(Path.Combine(left, "Fixture.dll")).RawAnonymousTypeNames;
                    var after = AssemblyReader.Read(Path.Combine(right, "Fixture.dll")).RawAnonymousTypeNames;
                    bool renumbered = before.Count == 2 && after.Count == 2 && !before.SequenceEqual(after, StringComparer.Ordinal);
                    if (!renumbered)
                    {
                        pass = false;
                        got += "; anonymous types did not renumber";
                    }
                    else got += "; anonymous types renumbered";
                }
            }
            catch (Exception error)
            {
                got = "ERROR " + error.Message;
            }
            results.Add(new CaseResult { Name = test.Name, Expected = test.Expected, Got = got, Pass = pass });
        }
        results.Add(PrivateDetailsOrderVeto(work));
        Console.WriteLine("case             expected                         got                                                             result");
        Console.WriteLine("---------------- -------------------------------- --------------------------------------------------------------- ------");
        foreach (var result in results)
            Console.WriteLine($"{result.Name,-16} {result.Expected,-32} {result.Got,-63} {(result.Pass ? "PASS" : "FAIL")}");
        return results.Count == cases.Length + 1 && results.All(r => r.Pass) ? 0 : 1;
    }

    static CaseResult PrivateDetailsOrderVeto(string work)
    {
        var left = new TypeModel { Key = "<PrivateImplementationDetails>", IsPrivateImplementationDetails = true };
        left.Fields.Add(new MemberModel { Key = "First" });
        left.Fields.Add(new MemberModel { Key = "Second" });
        var right = new TypeModel { Key = "<PrivateImplementationDetails>", IsPrivateImplementationDetails = true };
        right.Fields.Add(new MemberModel { Key = "Second" });
        right.Fields.Add(new MemberModel { Key = "First" });
        var deniedReport = new CompareReport();
        var allowedReport = new CompareReport();
        bool denied = CompiledComparison.CompareType(deniedReport, left, right, allowCompileOrder: false);
        bool allowed = CompiledComparison.CompareType(allowedReport, left, right, allowCompileOrder: true);
        var deniedLines = Enumerable.Range(0, CompareReport.SectionNames.Length).SelectMany(section => deniedReport[section]).ToList();
        var allowedLines = Enumerable.Range(0, CompareReport.SectionNames.Length).SelectMany(section => allowedReport[section]).ToList();
        int unexplained = deniedLines.Count(line => line.Class == DifferenceClass.Unexplained);
        int explained = allowedLines.Count(line => line.Class == DifferenceClass.ExplainedCompileOrder);
        string got = $"{denied}/{allowed}; {unexplained} UNEXPLAINED/{explained} explained compile-order";
        string reportPath = Path.Combine(work, "results", "pid-order-veto", "report.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
        File.WriteAllText(reportPath, $"allowCompileOrder=false/true: {got}\n", new UTF8Encoding(false));
        return new CaseResult
        {
            Name = "pid-order-veto",
            Expected = "False/True + 1 line each",
            Got = got,
            Pass = !denied && allowed && deniedLines.Count == 1 && unexplained == 1 && allowedLines.Count == 1 && explained == 1,
        };
    }

    static bool HasReportLine(string report, params string[] parts) =>
        report.Split('\n').Any(line => parts.All(part => line.Contains(part, StringComparison.Ordinal)));

    static string CreateFixture(string directory, string[] order, string testCase, string referenceA, string referenceB)
    {
        Directory.CreateDirectory(directory);
        string c = CSource.Replace("return 42;", testCase == "literal" ? "return 43;" : "return 42;", StringComparison.Ordinal);
        if (testCase == "attribute") c = c.Replace("public int Value()", "[System.Obsolete(\"x\")]\n    public int Value()", StringComparison.Ordinal);
        if (testCase == "const") c = c.Replace("public const string Text = \"literal\";", "public const string Text = \"changed\";", StringComparison.Ordinal);
        WriteSource(directory, "A.cs", ASource);
        WriteSource(directory, "B.cs", BSource);
        WriteSource(directory, testCase == "rename" ? "Sub/Lit2.cs" : "C.cs", c);
        WriteSource(directory, testCase == "reorder-plain" ? "Moved/D.cs" : "D.cs", DSource);
        WriteSource(directory, "E.cs", "public partial class Fields { public int First; }\n");
        WriteSource(directory, "F.cs", "public partial class Fields { public int Second; }\n");
        string g = GSource;
        if (testCase == "typeref-scope")
            g = g.Replace("One() => typeof(RefA::", "One() => typeof(RefB::", StringComparison.Ordinal)
                .Replace("Two() => typeof(RefB::", "Two() => typeof(RefA::", StringComparison.Ordinal);
        if (testCase == "generic-attribute") g = g.Replace("[Mark(1)]", "[Mark(2)]", StringComparison.Ordinal);
        WriteSource(directory, "G.cs", g);
        WriteSource(directory, "res.txt", "compiled comparison fixture resource\n");
        string logicalName = testCase == "resource" ? "Fixture.res2.txt" : "Fixture.res.txt";
        string compileItems = string.Join(Environment.NewLine, order.Select(path => $"    <Compile Include=\"{path.Replace('/', '\\')}\" />"));
        string project = $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <Deterministic>true</Deterministic>
    <Optimize>true</Optimize>
    <DebugType>portable</DebugType>
    <CheckForOverflowUnderflow>{(testCase == "overflow" ? "true" : "false")}</CheckForOverflowUnderflow>
    <PathMap>$(MSBuildProjectDirectory)={(testCase == "debug-only" ? "/x/" : "/_/")}</PathMap>
  </PropertyGroup>
  <ItemGroup>
{compileItems}
  </ItemGroup>
  <ItemGroup>
    <Reference Include="RefA">
      <HintPath>{System.Security.SecurityElement.Escape(referenceA)}</HintPath>
      <Aliases>RefA</Aliases>
    </Reference>
    <Reference Include="RefB">
      <HintPath>{System.Security.SecurityElement.Escape(referenceB)}</HintPath>
      <Aliases>RefB</Aliases>
    </Reference>
  </ItemGroup>
  <ItemGroup>
    <EmbeddedResource Include="res.txt">
      <LogicalName>{logicalName}</LogicalName>
    </EmbeddedResource>
  </ItemGroup>
</Project>
""";
        string path = Path.Combine(directory, "Fixture.csproj");
        File.WriteAllText(path, project, new UTF8Encoding(false));
        return path;
    }

    static void WriteSource(string directory, string relative, string content)
    {
        string path = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    static string BuildReference(string work, string name)
    {
        string directory = Path.Combine(work, name);
        WriteSource(directory, "Thing.cs", "namespace Shared { public class Thing {} }\n");
        string project = Path.Combine(directory, name + ".csproj");
        File.WriteAllText(project, """
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <Deterministic>true</Deterministic>
    <Optimize>true</Optimize>
    <DebugType>portable</DebugType>
    <CheckForOverflowUnderflow>false</CheckForOverflowUnderflow>
    <PathMap>$(MSBuildProjectDirectory)=/_/</PathMap>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Thing.cs" />
  </ItemGroup>
</Project>
""", new UTF8Encoding(false));
        return Path.Combine(BuildFixture(project, Path.Combine(work, "build-" + name + ".log"), name), name + ".dll");
    }

    static string BuildFixture(string project, string logPath, string assemblyName = "Fixture")
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add(project);
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("Release");
        start.ArgumentList.Add("-t:Build");
        start.ArgumentList.Add("-getItem:Compile");
        start.ArgumentList.Add("-p:RestoreSources=");
        using var process = Process.Start(start) ?? throw new CompareFailure("could not start dotnet for " + project);
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        string stdout = standardOutput.GetAwaiter().GetResult();
        string stderr = standardError.GetAwaiter().GetResult();
        File.WriteAllText(logPath, stdout + stderr, new UTF8Encoding(false));
        if (process.ExitCode != 0) throw new CompareFailure($"fixture build failed ({process.ExitCode}): {project}; log {logPath}");
        string output = Path.Combine(Path.GetDirectoryName(project), "bin", "Release", "net8.0");
        if (!File.Exists(Path.Combine(output, assemblyName + ".dll")) || !File.Exists(Path.Combine(output, assemblyName + ".pdb")))
            throw new CompareFailure($"fixture build did not produce {assemblyName}.dll and {assemblyName}.pdb: " + project);
        File.WriteAllText(Path.Combine(output, "compile-items.json"), stdout, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "tree.txt"), Path.GetDirectoryName(project), new UTF8Encoding(false));
        return output;
    }

    static string MakeSide(string buildOutput, string fixture, string side)
    {
        Directory.CreateDirectory(side);
        foreach (string name in new[] { "Fixture.dll", "Fixture.pdb", "compile-items.json" }) File.Copy(Path.Combine(buildOutput, name), Path.Combine(side, name), true);
        File.WriteAllText(Path.Combine(side, "tree.txt"), fixture, new UTF8Encoding(false));
        return side;
    }

    const string GSource = """
extern alias RefA;
extern alias RefB;

public class MarkAttribute : System.Attribute
{
    public MarkAttribute(int v) {}
}

public class Gen<[Mark(1)] T> {}

public class Use
{
    public System.Type One() => typeof(RefA::Shared.Thing);
    public System.Type Two() => typeof(RefB::Shared.Thing);
    public void M<[Mark(1)] U>() {}
}
""";

    const string ASource = """
using System;

public partial class Frag
{
    static int[] Numbers = new int[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32 };
    int value = Seed();

    static int Seed() { return 7; }

    public int First(int input)
    {
        int captured = input + value;
        Func<int> lambda = () => captured + Numbers[0];
        return lambda();
    }
}
""";

    const string BSource = """
using System;
using System.Collections.Generic;

public partial class Frag
{
    static int[] MoreNumbers = new int[] { 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64 };
    int other = OtherSeed();

    static int OtherSeed() { return 3; }

    public IEnumerable<int> Second(int input)
    {
        int captured = input + other;
        Func<int> lambda = () => captured + MoreNumbers[0];
        yield return lambda();
    }
}
""";

    const string CSource = """
public class Lit
{
    public const string Text = "literal";

    public int Value() { return 42; }

    public object Anonymous(int value)
    {
        var item = new { Name = "literal", Value = value };
        return item;
    }
}
""";

    const string DSource = """
using System;

public class Other
{
    public object Anonymous(int value)
    {
        var item = new { Value = value, Name = "D", Extra = true };
        return item;
    }

    public int Lambda(int input)
    {
        Func<int, int> lambda = value => value + input;
        return lambda(input);
    }
}
""";
}
