using System;
using System.Collections.Generic;
using System.IO;

// SU-0013 phase 2, gate G3 (Fable 15). The game makes its mod systems from Assembly.GetTypes(), which follows the
// assembly's type table, and sorts all mods' systems together with a stable OrderBy(ExecuteOrder) on the full double
// (VintagestoryLib ModContainer.cs:614, ModLoader.cs:242, :256, decompiled 1.22.7). Earth has ties (EarthWeather,
// EarthElevationSystem, EarthFaunaSystem at 0.06; EarthPlants, EarthThunder at 0.07; the systems that keep vanilla's
// 0.1). The compiler lays out the type table in the order of the source files, which EarthMap.csproj takes by path: a
// pure move can change the type order, and where that reorders systems of equal ExecuteOrder it changes which starts
// first, with it handler registration and the order of Harmony owners.
//
//   dotnet run -c Release --project tools\ModSystemOrder -- <EarthMap.dll> [--game <folder>]                 the start order
//   dotnet run -c Release --project tools\ModSystemOrder -- <base EarthMap.dll> <candidate> [--game <folder>]  exit 1 if it differs
//       [--declared <file>]: the base's orders changed as the file declares (lines "type old new"; SU-0013 B2, target.md
//       19) before the exact comparison, so only those doubles may differ and every system keeps its relative order
//       (a line "type old moved": the system left Earth for a test mod, SU-0013 B2-Probe)
//
// What counts as a mod system and its order, and what fails: StartOrderReader. Tests: tests/ModSystemOrderTests
// (small compiled fixture assemblies, no game).
static class Program
{
    static int Main(string[] args)
    {
        var positional = new List<string>();
        string game = Environment.GetEnvironmentVariable("VINTAGE_STORY");
        string declaredPath = null;
        if (string.IsNullOrEmpty(game)) game = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vintagestory");
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--game" && i + 1 < args.Length) game = args[++i];
            else if (args[i] == "--declared" && i + 1 < args.Length) declaredPath = args[++i];
            else positional.Add(args[i]);
        }
        if (positional.Count < 1 || positional.Count > 2 || (declaredPath != null && positional.Count != 2))
        { Console.Error.WriteLine("usage: ModSystemOrder <dll> [<candidate dll> [--declared <file>]] [--game <folder>]"); return 2; }

        using var reader = new ModSystemOrder.StartOrderReader(game);
        var first = reader.Read(positional[0]);
        if (positional.Count == 1)
        {
            foreach (var (name, order) in first) Console.WriteLine($"{ModSystemOrder.StartOrderReader.Show(order),-22} {name}");
            Console.WriteLine($"{first.Count} mod systems");
            foreach (string p in reader.Problems) Console.WriteLine("PROBLEM " + p);
            return reader.Problems.Count == 0 ? 0 : 1;
        }
        var second = reader.Read(positional[1]);
        Console.WriteLine($"base {positional[0]}: {first.Count} mod systems; candidate {positional[1]}: {second.Count}");
        if (declaredPath != null)
        {
            var declared = ModSystemOrder.StartOrderReader.ReadDeclared(declaredPath);
            first = ModSystemOrder.StartOrderReader.Declare(first, declared, reader.Problems);
            Console.WriteLine($"declared {declaredPath}: {declared.Count} order changes applied to the base (the base column shows them)");
        }
        bool same = reader.Problems.Count == 0 && ModSystemOrder.StartOrderReader.Same(first, second);
        for (int i = 0; i < Math.Max(first.Count, second.Count); i++)
        {
            string a = i < first.Count ? $"{ModSystemOrder.StartOrderReader.Show(first[i].order),-22} {first[i].name}" : "-";
            string b = i < second.Count ? $"{ModSystemOrder.StartOrderReader.Show(second[i].order),-22} {second[i].name}" : "-";
            Console.WriteLine($"{i + 1,3}  {a,-70} {(a == b ? "" : b)}");
        }
        foreach (string p in reader.Problems) Console.WriteLine("PROBLEM " + p);
        Console.WriteLine(same ? "RESULT same start order" : "RESULT the start order differs");
        return same ? 0 : 1;
    }
}
