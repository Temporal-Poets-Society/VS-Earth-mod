// Signed SU-0013 V-R-Trees map (target.md 20.7). One complete resolved method signature, no type-wide replacement.
// Metadata, bodies, locals, exception regions, branches and owning-type changes still compare normally. Splitting the
// coverage body into ReportCoverage is a narrow edit, never a move-tier explanation from this identity map.
static class TreeBridgeMap
{
    const string Supplier = "[VSEssentials, Version=1.22.7.0, Culture=neutral, PublicKeyToken=null]Vintagestory.ServerMods.WgenTreeSupplier";
    internal const string Old = "Void EarthMap.EarthTrees::LoadedTreesPostfix(" + Supplier + ")";
    internal const string New = "Void EarthMap.PatchVanilla::LoadedTreesPostfix(" + Supplier + ")";
    internal static string Method(string identity) => identity == Old ? New : identity;

    internal static void Verify()
    {
        if (Method(Old) != New || Method(New) != New) throw new CompareFailure("tree bridge exact identity map failed");
        foreach (string other in new[] { Old.Replace("LoadedTreesPostfix", "OtherPostfix"), Old.Replace("Void ", "Boolean "),
            Old.Replace(")", ",Int32)"), Old.Replace("1.22.7.0", "1.23.0.0"), Old.Replace("EarthMap.EarthTrees", "Other.EarthTrees") })
            if (Method(other) != other) throw new CompareFailure("tree bridge map widened beyond its exact signature: " + other);
        var a = new TypeModel { Key = "EarthMap.PatchVanilla", Methods = new() { new MethodModel { Key = New, Body = new() { "ret" } } } };
        var b = new TypeModel { Key = a.Key, Methods = new() { new MethodModel { Key = New, Body = new() { "nop", "ret" } } } };
        var report = new CompareReport();
        CompiledComparison.CompareType(report, a, b, false);
        if (report.UnexplainedCount != 1) throw new CompareFailure("tree bridge map concealed a body difference");
    }
}
