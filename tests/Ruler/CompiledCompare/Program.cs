// Command-line entry point for the compiled comparison (Earth SU-0013, plan 13.4 / 13.9 point 2).
static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0) return Usage();
            if (args[0] == "tree-map-selftest")
            {
                TreeBridgeMap.Verify();
                if (args.Length > 1)
                {
                    var assembly = AssemblyReader.Read(args[1]);
                    int count = assembly.Types.SelectMany(t => t.Methods).Count(m => m.Key == TreeBridgeMap.New);
                    if (count != 1) throw new CompareFailure("expected one resolved tree coverage bridge, found " + count);
                }
                Console.WriteLine("PASS tree bridge IL map: exact pair, 5 near misses, changed body rejected");
                return 0;
            }
            if (args[0] == "compare")
            {
                string left = null, right = null, output = null, name = "EarthMap.dll";
                for (int i = 1; i < args.Length; i++)
                {
                    string value = i + 1 < args.Length ? args[i + 1] : null;
                    switch (args[i])
                    {
                        case "--base": left = RequiredValue(args, ref i); break;
                        case "--candidate": right = RequiredValue(args, ref i); break;
                        case "--out": output = RequiredValue(args, ref i); break;
                        case "--name": name = RequiredValue(args, ref i); break;
                        default: throw new CompareFailure("unknown or incomplete compare argument: " + args[i]);
                    }
                    if (value == null) throw new CompareFailure("missing value after " + args[i]);
                }
                if (left == null || right == null || output == null) return Usage();
                return CompiledComparison.Run(left, right, name, output);
            }
            if (args[0] == "selftest")
            {
                string work = null;
                for (int i = 1; i < args.Length; i++)
                {
                    if (args[i] != "--work") throw new CompareFailure("unknown selftest argument: " + args[i]);
                    work = RequiredValue(args, ref i);
                }
                if (work == null) return Usage();
                return SelfTest.Run(work);
            }
            return Usage();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("cannot run: " + error.Message);
            return 2;
        }
    }

    static string RequiredValue(string[] args, ref int index)
    {
        if (index + 1 >= args.Length) throw new CompareFailure("missing value after " + args[index]);
        return args[++index];
    }

    static int Usage()
    {
        Console.Error.WriteLine("usage:");
        Console.Error.WriteLine("  dotnet CompiledCompare.dll compare --base <dir> --candidate <dir> --out <report.txt> [--name <AssemblyFile>]");
        Console.Error.WriteLine("  dotnet CompiledCompare.dll selftest --work <empty dir>");
        return 2;
    }
}
