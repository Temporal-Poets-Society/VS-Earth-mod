using System;
using System.Collections.Generic;
using System.Linq;

namespace VsApiCheck.Fixture
{
    // Types the checker's own test binds against (review 6): each member is shaped so that a lookup Earth could write
    // finds it or must not. Not used by anything else.
#pragma warning disable CS0169, CS0414, CS0649
    public class FxBase
    {
        private int baseOnly;
        protected int baseProtected;
    }

    public class FxSave : FxBase
    {
        private int MapSizeY;
        public static int Shared;
        public int MapSizeX;
        public float Speed;
        public int GetOnly { get; }
        public int GetSet { get; set; }
        public void Init(int x, int y, int z) { }
        private void Hidden(int x, int y, int z) { }
        public static void StaticInit(int x, int y, int z) { }
    }
#pragma warning restore CS0169, CS0414, CS0649
}

namespace VsApiCheck
{
    /// <summary>
    /// (review 6) The checker's own test: lookups as Earth writes them (AccessTools, Type.Get* with its binding flags, a
    /// property's accessor, a field's type) against fixture types, each with the answer Earth's own lookup would get.
    /// <c>VsApiCheck --self-test</c>; exit 1 when the checker answers one of them differently.
    /// </summary>
    public static class SelfTest
    {
        const int PublicInstance = 4 | 16, AllInstance = 4 | 16 | 32;
        const string T = "VsApiCheck.Fixture.FxSave";

        public static int Run(Runtime rt)
        {
            var cases = new List<(Lookup lookup, bool found, string what)>
            {
                (new Lookup { Kind = "field", Type = T, Member = "MapSizeX", Via = "Type.GetField", Flags = PublicInstance }, true, "a public instance field with Public|Instance"),
                (new Lookup { Kind = "field", Type = T, Member = "MapSizeY", Via = "Type.GetField", Flags = PublicInstance }, false, "visibility: a private field with Public|Instance"),
                (new Lookup { Kind = "field", Type = T, Member = "Shared", Via = "Type.GetField", Flags = PublicInstance }, false, "staticness: a static field with Public|Instance"),
                (new Lookup { Kind = "field", Type = T, Member = "baseOnly", Via = "Type.GetField", Flags = AllInstance }, false, "inheritance: a base type's private field with Instance|Public|NonPublic"),
                (new Lookup { Kind = "field", Type = T, Member = "baseOnly", Via = "AccessTools.Field" }, true, "inheritance: AccessTools.Field finds a base type's private field"),
                (new Lookup { Kind = "field", Type = T, Member = "baseOnly", Via = "AccessTools.DeclaredField" }, false, "AccessTools.DeclaredField does not look in base types"),
                (new Lookup { Kind = "field", Type = T, Member = "Speed", Via = "AccessTools.FieldRefAccess", FieldType = "System.Int64" }, false, "a field's type: FieldRefAccess<long> on a float field"),
                (new Lookup { Kind = "field", Type = T, Member = "Speed", Via = "AccessTools.FieldRefAccess", FieldType = "System.Single" }, true, "FieldRefAccess<float> on a float field"),
                (new Lookup { Kind = "property", Type = T, Member = "GetOnly", Via = "AccessTools.PropertySetter" }, false, "a missing accessor: PropertySetter of a get-only property"),
                (new Lookup { Kind = "property", Type = T, Member = "GetOnly", Via = "AccessTools.PropertyGetter" }, true, "PropertyGetter of a get-only property"),
                (new Lookup { Kind = "property", Type = T, Member = "GetSet", Via = "Type.GetProperty" }, true, "Type.GetProperty(name) of a public property"),
                (new Lookup { Kind = "method", Type = T, Member = "Init", Via = "Type.GetMethod", Flags = PublicInstance, Parameters = new List<string> { "System.Int32", "System.Int32", "System.Int32" } }, true, "a public instance method by its types"),
                (new Lookup { Kind = "method", Type = T, Member = "Hidden", Via = "Type.GetMethod", Flags = PublicInstance, Parameters = new List<string> { "System.Int32", "System.Int32", "System.Int32" } }, false, "visibility: a private method with Public|Instance"),
                (new Lookup { Kind = "method", Type = T, Member = "StaticInit", Via = "Type.GetMethod", Flags = PublicInstance, Parameters = new List<string> { "System.Int32", "System.Int32", "System.Int32" } }, false, "staticness: a static method with Public|Instance"),
                (new Lookup { Kind = "method", Type = T, Member = "Init", Via = "Type.GetMethod", Flags = PublicInstance, Parameters = new List<string> { "System.Int32", "System.Int32" } }, false, "parameter types: no Init(int, int)"),
                (new Lookup { Kind = "method", Type = T, Member = "Hidden", Via = "AccessTools.Method", Parameters = new List<string> { "System.Int32", "System.Int32", "System.Int32" } }, true, "AccessTools.Method finds a private method"),
            };
            int failures = 0;
            foreach (var (lookup, found, what) in cases)
            {
                string problem = rt.Check(lookup);
                bool ok = (problem == null) == found;
                if (!ok) failures++;
                Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {(problem ?? "found")}");
            }
            Console.WriteLine(failures == 0 ? $"PASS {cases.Count} checker self-test cases" : $"FAIL {failures} of {cases.Count} checker self-test cases");
            return failures == 0 ? 0 : 1;
        }
    }
}
