using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Threading;
using EarthMap.Core;

namespace VolcanoTests
{
    /// <summary>
    /// (SU-0013 Vo, target.md 16.6, Vo-1) The two tables Vo reads at type initialisation, published safely:
    /// - <b>The rule, in IL:</b> in Core.Geothermal and Core.HoloceneCones, every stsfld to a static field of either type is
    ///   in that type's .cctor; every static field of the two types that is not a literal (const) is initonly (EA-0315 emptied
    ///   the allow-list: Geothermal.bodies is readonly since V2-H).
    /// - <b>The interleaved run:</b> 20 fresh child processes; in each, 32 threads behind one barrier first-touch
    ///   HoloceneCones.Near or Geothermal.Bodies, then dump both tables; every dump must equal the pinned one.
    /// </summary>
    static class Init
    {
        static readonly string[] Types = { "EarthMap.Core.Geothermal", "EarthMap.Core.HoloceneCones" };

        /// <summary>The rule's breaches (empty when it holds), over every method of the assembly.</summary>
        public static List<string> Rule(Assembly a)
        {
            var bad = new List<string>();
            foreach (string name in Types)
            {
                var t = a.GetType(name, true);
                foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (f.IsLiteral) continue;
                    string full = name + "." + f.Name;
                    if (!f.IsInitOnly) bad.Add($"{full} is a static field neither const nor readonly");
                }
            }
            using var fs = File.OpenRead(a.Location);
            using var pe = new PEReader(fs);
            var md = pe.GetMetadataReader();
            int scanned = 0, stores = 0;
            foreach (var th in md.TypeDefinitions)
            {
                var td = md.GetTypeDefinition(th);
                string owner = FullName(md, th);
                foreach (var mh in td.GetMethods())
                {
                    var m = md.GetMethodDefinition(mh);
                    if (m.RelativeVirtualAddress == 0) continue;
                    scanned++;
                    string method = md.GetString(m.Name);
                    foreach (var (op, token) in Instructions(pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes()))
                    {
                        if (op != OpCodes.Stsfld.Value) continue;
                        var h = MetadataTokens.EntityHandle(token);
                        if (h.Kind != HandleKind.FieldDefinition) continue;
                        var fd = md.GetFieldDefinition((FieldDefinitionHandle)h);
                        string fowner = FullName(md, fd.GetDeclaringType());
                        if (!Types.Contains(fowner)) continue;
                        stores++;
                        if (method != ".cctor" || owner != fowner)
                            bad.Add($"{owner}.{method} stores {fowner}.{md.GetString(fd.Name)} outside {fowner}'s .cctor");
                    }
                }
            }
            if (stores == 0) bad.Add("no store to the two types' statics found at all: the scan read nothing");
            Console.WriteLine($"  init rule: {scanned} method bodies scanned, {stores} stores to the two types' statics");
            return bad;
        }

        static string FullName(MetadataReader md, TypeDefinitionHandle h)
        {
            var t = md.GetTypeDefinition(h);
            string n = md.GetString(t.Name);
            var outer = t.GetDeclaringType();
            if (!outer.IsNil) return FullName(md, outer) + "+" + n;
            string ns = md.GetString(t.Namespace);
            return ns.Length == 0 ? n : ns + "." + n;
        }

        static Dictionary<ushort, OpCode> opcodes;

        /// <summary>Each instruction's opcode value and its 4-byte token operand (0 for others).</summary>
        public static IEnumerable<(ushort Op, int Token)> Instructions(byte[] il)
        {
            opcodes ??= typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => (ushort)o.Value);
            int i = 0;
            while (i < il.Length)
            {
                ushort v = il[i++];
                if (v == 0xFE) v = (ushort)(0xFE00 | il[i++]);
                if (!opcodes.TryGetValue(v, out var op)) throw new InvalidDataException($"unknown opcode 0x{v:x} at IL_{i:x4}");
                int token = 0;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: i += 1; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineField: case OperandType.InlineMethod: case OperandType.InlineSig: case OperandType.InlineString:
                    case OperandType.InlineTok: case OperandType.InlineType:
                        token = BitConverter.ToInt32(il, i); i += 4; break;
                    case OperandType.InlineI: case OperandType.InlineBrTarget: case OperandType.ShortInlineR: i += 4; break;
                    case OperandType.InlineI8: case OperandType.InlineR: i += 8; break;
                    case OperandType.InlineSwitch: int n = BitConverter.ToInt32(il, i); i += 4 + 4 * n; break;
                    default: throw new InvalidDataException("operand type " + op.OperandType);
                }
                yield return (v, token);
            }
        }

        public const int Processes = 20, Threads = 32;

        /// <summary>The interleaved run: <see cref="Processes"/> fresh children; returns how many failed.</summary>
        public static int Interleaved(out string note)
        {
            int failed = 0;
            var notes = new List<string>();
            for (int k = 0; k < Processes; k++)
            {
                var psi = Child("--init-child");
                using var p = Process.Start(psi);
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) { failed++; if (notes.Count < 3) notes.Add($"process {k + 1}: exit {p.ExitCode}: {output.Trim().Split('\n').LastOrDefault()}"); }
            }
            note = $"{Processes - failed} of {Processes} processes equal to the sequential dump" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : "");
            return failed;
        }

        /// <summary>This test program run again in a fresh process with the given arguments.</summary>
        public static ProcessStartInfo Child(params string[] args)
        {
            string host = Environment.ProcessPath;
            var psi = new ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(typeof(Init).Assembly.Location);
            foreach (var a in args) psi.ArgumentList.Add(a);
            return psi;
        }

        /// <summary>One child: nothing touches the two types before the barrier; then each thread first-touches one of them and
        /// dumps both tables. Exit 0 when every thread's dumps equal the pinned ones.</summary>
        public static int ChildRun()
        {
            var core = typeof(HoloceneCones).Assembly; // typeof runs no type initialiser
            var barrier = new Barrier(Threads);
            var results = new string[Threads];
            var threads = new Thread[Threads];
            for (int t = 0; t < Threads; t++)
            {
                int me = t;
                threads[t] = new Thread(() =>
                {
                    barrier.SignalAndWait();
                    try
                    {
                        int n = 0;
                        if (me % 2 == 0) foreach (var _ in HoloceneCones.Near(-90 + 180.0 * me / Threads)) n++;
                        else n = Geothermal.Bodies.Count;
                        var a = Catalogues.Peaks(core);
                        var b = Catalogues.Lakes(core);
                        results[me] = a.Sha == Pinned.PeaksSha && a.Rows == Pinned.PeaksRows && b.Sha == Pinned.LakesSha && b.Rows == Pinned.LakesRows
                            ? null : $"thread {me}: peaks {a.Rows} {a.Sha}, lakes {b.Rows} {b.Sha}";
                    }
                    catch (Exception e) { results[me] = $"thread {me}: {e.GetType().Name}: {e.Message}"; }
                });
                threads[t].Start();
            }
            foreach (var th in threads) th.Join();
            var bad = results.Where(r => r != null).ToList();
            Console.WriteLine(bad.Count == 0 ? $"all {Threads} threads equal" : $"{bad.Count} of {Threads} threads differ; first: {bad[0]}");
            return bad.Count == 0 ? 0 : 1;
        }
    }
}
