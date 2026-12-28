using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace EarthHandlerOrderProbe
{
    /// <summary>
    /// The order Harmony runs one kind of patch on one method in, each entry with its own owner (SU-0013, the patch-order
    /// test; Codex's review of claude/pilot-prereqs). Harmony's public PatchProcessor.GetSortedPatchMethods gives methods
    /// only, so a patch method two owners registered could not be told apart; Harmony's own sorter (HarmonyLib.PatchSorter,
    /// internal: constructor (Patch[], bool), Sort() returning the Patch objects) gives the patches. It is called by
    /// reflection and checked against the public methods' order; if it is missing or disagrees, this throws, and the probe
    /// records the error instead of a run order (tools/Test-PatchOrder.ps1 rejects such a record). Only Harmony is needed,
    /// so tests/HandlerOrderProbeTests compiles this file and checks it with real patches.
    /// </summary>
    public static class PatchRunOrder
    {
        public static List<Patch> Of(MethodBase original, Patch[] patches)
        {
            if (patches.Length == 0) return new List<Patch>();
            var sorterType = typeof(Harmony).Assembly.GetType("HarmonyLib.PatchSorter")
                ?? throw new InvalidOperationException("Harmony " + typeof(Harmony).Assembly.GetName().Version + " has no HarmonyLib.PatchSorter");
            var ctor = sorterType.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Patch[]), typeof(bool) }, null)
                ?? throw new InvalidOperationException("HarmonyLib.PatchSorter has no constructor (Patch[], bool)");
            var sort = sorterType.GetMethod("Sort", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)
                ?? throw new InvalidOperationException("HarmonyLib.PatchSorter has no Sort()");
            var sorted = ((Patch[])sort.Invoke(ctor.Invoke(new object[] { patches, false }), null)).ToList();
            // the public order of the methods must be the same, or this is not the sort Harmony uses
            var methods = PatchProcessor.GetSortedPatchMethods(original, patches);
            if (methods.Count != sorted.Count || !methods.Zip(sorted, (m, p) => m == p.PatchMethod).All(x => x))
                throw new InvalidOperationException("Harmony's sorted patches disagree with PatchProcessor.GetSortedPatchMethods");
            return sorted;
        }

        /// <summary>"owner Type.Method" for each patch, in run order.</summary>
        public static List<string> Labels(MethodBase original, Patch[] patches) =>
            Of(original, patches).Select(p => p.owner + " " + p.PatchMethod.DeclaringType?.FullName + "." + p.PatchMethod.Name).ToList();
    }
}
