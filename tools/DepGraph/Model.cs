using System.Collections.Generic;

namespace DepGraph
{
    /// <summary>What the tool cannot read from the compiler: depgraph.config.json.</summary>
    public sealed class Config
    {
        public string[] Sources { get; set; } = { "src" };
        public string CoreFolder { get; set; } = "src/Core";
        /// <summary>(SU-0013 phase 2, docs/architecture/target.md) A file is game-free when any of its folders has this name
        /// (src/Core/... today, src/&lt;Mechanic&gt;/Core/... after a move), as well as when it is under <see cref="CoreFolder"/>.
        /// Null: only <see cref="CoreFolder"/> counts.</summary>
        public string CoreSegment { get; set; }
        public string SavedParamsType { get; set; } = "EarthMap.EarthParams";
        public string[] NotRulesNumbers { get; set; } = new string[0];
        public string[] FactFiles { get; set; } = new string[0];
        public string[] NameUseFolders { get; set; } = new string[0];
        public string[] ContractDocs { get; set; } = new string[0];
        public int BigTypeLines { get; set; } = 800;
    }

    public sealed class Options
    {
        /// <summary>The Earth checkout whose sources are read.</summary>
        public string Root;
        /// <summary>The game folder (VintagestoryAPI.dll, Mods, Lib), as EarthMap.csproj's VintageStoryPath.</summary>
        public string GamePath;
        /// <summary>The .NET runtime folder compiled against (the highest 10.x when null, as EarthMap.csproj).</summary>
        public string RuntimeDir;
        /// <summary>depgraph.config.json (beside the tool when null).</summary>
        public string ConfigPath;
    }

    /// <summary>A top-level type with its partial parts and nested types merged: one node of the graph.</summary>
    public sealed class TypeNode
    {
        public string Name { get; set; }
        /// <summary>The type it is nested in, null for a top-level type. (review 5) A nested type is a node of its own.</summary>
        public string Outer { get; set; }
        /// <summary>core (every part under the Core folder), adapter (none), mixed (a partial type with parts on both sides:
        /// it gets Core's checks, and Earth should have none).</summary>
        public string Layer { get; set; }
        public string Kind { get; set; }
        public string Access { get; set; }
        /// <summary>Lines of its declarations (comments above them included), all parts, nested types included: the type's
        /// size as a reader meets it.</summary>
        public int Lines { get; set; }
        /// <summary>Lines less those of its nested types: what the totals and the cycles' sizes add up.</summary>
        public int OwnLines { get; set; }
        public List<string> Files { get; set; } = new List<string>();
        public int Members { get; set; }
        /// <summary>(SU-0013 weather pilot) The names of its declared members, ordinal, each once (overloads, a property's
        /// accessors and an event's are one name; constructors and compiler-made members left out): what a mechanic's page may
        /// name as Type.Member (DepGraphTests' page-names check).</summary>
        public List<string> MemberNames { get; set; } = new List<string>();
        public int NestedTypes { get; set; }
        /// <summary>Other source types that use it / that it uses.</summary>
        public int In { get; set; }
        public int Out { get; set; }
        /// <summary>The strongly connected component it is in (its id in <see cref="Result.Components"/>); 0 when it is in no cycle.</summary>
        public int Component { get; set; }
        /// <summary>Assemblies other than Earth's and the .NET runtime's that it uses (the game's, Harmony, protobuf-net, ...).</summary>
        public List<string> External { get; set; } = new List<string>();
    }

    public sealed class GraphNumbers
    {
        public string Graph { get; set; }
        public int Nodes { get; set; }
        public int Edges { get; set; }
        public int CoreLargestCycle { get; set; }
        public int CoreLargestCycleLines { get; set; }
        public int AdapterLargestCycle { get; set; }
        public int AdapterLargestCycleLines { get; set; }
        public int MixedLargestCycle { get; set; }
    }

    public sealed class Edge
    {
        public string From { get; set; }
        public string To { get; set; }
        /// <summary>Places in From's code that bind to To.</summary>
        public int Count { get; set; }
        /// <summary>Of them, the places that read a constant of To (a const field or an enum member), which the compiler copies
        /// into From: an edge whose every use is a constant moves to a lower type without changing the program.</summary>
        public int Constants { get; set; }
        /// <summary>The first of them.</summary>
        public string At { get; set; }
    }

    /// <summary>A strongly connected component of more than one type: a dependency cycle.</summary>
    public sealed class Component
    {
        public int Id { get; set; }
        public string Layer { get; set; }
        public int Size { get; set; }
        public int Lines { get; set; }
        public List<string> Types { get; set; } = new List<string>();
    }

    /// <summary>One place that reads (or writes) a saved rules number or a value computed only from them.</summary>
    public sealed class RulesUse
    {
        /// <summary>What is read: Type.Member, or Type.Member(parameter) / Type.Member:local.</summary>
        public string Symbol { get; set; }
        /// <summary>saved (a field of the saved params), fact (a member of a rules-facts type), derived (any other value
        /// computed only from saved numbers and constants).</summary>
        public string Kind { get; set; }
        /// <summary>read, write, readwrite, nameof.</summary>
        public string Access { get; set; }
        /// <summary>The saved numbers it comes from ("?Type" where the flow into a facts type was not traced).</summary>
        public List<string> Roots { get; set; } = new List<string>();
        public string File { get; set; }
        public int Line { get; set; }
        public string Type { get; set; }
        public string Member { get; set; }
        /// <summary>True when the symbol also takes values that are not computed from rules numbers (a shared parameter or field).</summary>
        public bool Mixed { get; set; }
    }

    public sealed class RulesNumber
    {
        public string Name { get; set; }
        public int ProtoMember { get; set; }
        /// <summary>named (its name says Rules or Version) or other (another saved int: a version or an option's switch).</summary>
        public string Group { get; set; }
        public int SavedReads { get; set; }
        public int DerivedReads { get; set; }
        public int Writes { get; set; }
        public int ReadingTypes { get; set; }
        public int ReadingFiles { get; set; }
    }

    public sealed class MemberReport
    {
        public string Symbol { get; set; }
        public string Kind { get; set; }
        public string Access { get; set; }
        /// <summary>unused (no reference in src) or write-only (a field or property that is set and never read).</summary>
        public string State { get; set; }
        /// <summary>Why it may still be needed, first that applies: attributed, named-in-string, contract, public,
        /// tests-only; or internal: nothing found.</summary>
        public string Bucket { get; set; }
        public string At { get; set; }
    }

    public sealed class Totals
    {
        public int Files { get; set; }
        public int FileLines { get; set; }
        public int Types { get; set; }
        public int TypeLines { get; set; }
        public int Edges { get; set; }
        public int CyclicTypes { get; set; }
        public int Components { get; set; }
        public int LargestComponent { get; set; }
        public int LargestComponentLines { get; set; }
        public int BigTypes { get; set; }
    }

    public sealed class Result
    {
        public string Tool { get; set; } = "tools/DepGraph 1";
        public string Commit { get; set; }
        /// <summary>SHA-256 over the source files' paths and bytes: what was measured, whatever the checkout says.</summary>
        public string SourceHash { get; set; }
        public string Compiler { get; set; }
        public string Game { get; set; }
        public Totals All { get; set; } = new Totals();
        public Totals Core { get; set; } = new Totals();
        public Totals Adapter { get; set; } = new Totals();
        /// <summary>Edges from a Core type to a type outside Core, and Core types that use a game assembly: both must be 0.</summary>
        public int CoreToAdapterEdges { get; set; }
        public int CoreTypesUsingGame { get; set; }
        /// <summary>Partial types with parts in and outside Core (review 3).</summary>
        public List<string> MixedTypes { get; set; } = new List<string>();
        /// <summary>Other graphs over the same sources, to show where the numbers come from (review 5).</summary>
        public List<GraphNumbers> Comparison { get; set; } = new List<GraphNumbers>();
        public List<TypeNode> Types { get; set; } = new List<TypeNode>();
        public List<Edge> Edges { get; set; } = new List<Edge>();
        public List<Component> Components { get; set; } = new List<Component>();
        public List<RulesNumber> RulesNumbers { get; set; } = new List<RulesNumber>();
        public List<RulesUse> RulesUses { get; set; } = new List<RulesUse>();
        public List<MemberReport> Members { get; set; } = new List<MemberReport>();
        public List<string> UnreferencedTypes { get; set; } = new List<string>();
        /// <summary>Every #if and #elif in the sources (file:line and the directive). The tool parses without preprocessor
        /// symbols, so the graph is exact only while this is empty; DepGraphTests fails otherwise.</summary>
        public List<string> ConditionalDirectives { get; set; } = new List<string>();
    }
}
