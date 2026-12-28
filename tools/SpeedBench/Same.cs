using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>Whether two object graphs hold the same values: every field of every object reached, bit for bit, a dictionary by
/// its keys. Objects the two share are the same by that; types and fields named in skip (caches that only save work, each
/// model's own number) are left out and counted.</summary>
sealed class Same
{
    readonly HashSet<string> skip;
    readonly HashSet<(object, object)> seen = new(new Pairs());
    readonly Stack<(object A, object B, string Path)> todo = new();
    readonly Dictionary<Type, FieldInfo[]> fields = new();
    public readonly Dictionary<string, int> Differences = new(), Skipped = new();
    public long Objects;

    public Same(params string[] skip) => this.skip = skip.ToHashSet();

    sealed class Pairs : IEqualityComparer<(object, object)>
    {
        public bool Equals((object, object) x, (object, object) y) => ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);
        public int GetHashCode((object, object) p) => HashCode.Combine(RuntimeHelpers.GetHashCode(p.Item1), RuntimeHelpers.GetHashCode(p.Item2));
    }

    public void Compare(object a, object b, string path)
    {
        Visit(a, b, path);
        while (todo.Count > 0)
        {
            var (x, y, at) = todo.Pop();
            Objects++;
            Look(x, y, at);
        }
    }

    void Differ(string path, string what) => Differences[path + ": " + what] = Differences.GetValueOrDefault(path + ": " + what) + 1;

    void Visit(object a, object b, string path)
    {
        if (ReferenceEquals(a, b)) return;
        if (a == null || b == null) { Differ(path, a == null ? "only in the second" : "only in the first"); return; }
        var t = a.GetType();
        if (t != b.GetType()) { Differ(path, t.Name + " / " + b.GetType().Name); return; }
        if (skip.Contains(t.Name.Split('`')[0])) { Skipped[t.Name] = Skipped.GetValueOrDefault(t.Name) + 1; return; }
        if (t.IsPrimitive || t.IsEnum || a is string || a is decimal)
        {
            bool same = a is double d ? BitConverter.DoubleToInt64Bits(d) == BitConverter.DoubleToInt64Bits((double)b)
                : a is float f ? BitConverter.SingleToInt32Bits(f) == BitConverter.SingleToInt32Bits((float)b) : a.Equals(b);
            if (!same) Differ(path, "another value");
        }
        else if (t.IsValueType) Fields(a, b, t, path);
        else if (seen.Add((a, b))) todo.Push((a, b, path));
    }

    void Look(object a, object b, string path)
    {
        var t = a.GetType();
        if (a is Array x)
        {
            var y = (Array)b;
            if (x.Length != y.Length) { Differ(path, "another length"); return; }
            var et = t.GetElementType();
            if (et.IsPrimitive)
            {
                if (et == typeof(IntPtr) || et == typeof(UIntPtr)) return;
                var bx = new byte[Buffer.ByteLength(x)];
                var by = new byte[bx.Length];
                Buffer.BlockCopy(x, 0, bx, 0, bx.Length);
                Buffer.BlockCopy(y, 0, by, 0, by.Length);
                if (!bx.AsSpan().SequenceEqual(by)) Differ(path, "other values");
                return;
            }
            var i = x.GetEnumerator();
            var j = y.GetEnumerator();
            while (i.MoveNext() && j.MoveNext()) Visit(i.Current, j.Current, path + "[]");
            return;
        }
        if (a is Delegate p)
        {
            if (p.Method != ((Delegate)b).Method) Differ(path, "another method");
            else Visit(p.Target, ((Delegate)b).Target, path + ".Target");
            return;
        }
        if (a is IDictionary m)
        {
            var n = (IDictionary)b;
            if (m.Count != n.Count) { Differ(path, "another count"); return; }
            foreach (DictionaryEntry e in m)
                if (!n.Contains(e.Key)) Differ(path, "a key only in the first"); else Visit(e.Value, n[e.Key], path + "{}");
            return;
        }
        if (a is IList l && t.Namespace == "System.Collections.Generic")
        {
            var k = (IList)b;
            if (l.Count != k.Count) { Differ(path, "another count"); return; }
            for (int i = 0; i < l.Count; i++) Visit(l[i], k[i], path + "[]");
            return;
        }
        Fields(a, b, t, path);
    }

    void Fields(object a, object b, Type t, string path)
    {
        if (!fields.TryGetValue(t, out var own))
        {
            var all = new List<FieldInfo>();
            for (var u = t; u != null && u != typeof(object); u = u.BaseType)
                all.AddRange(u.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            fields[t] = own = all.ToArray();
        }
        foreach (var f in own)
        {
            if (f.FieldType.IsPointer) continue;
            string name = t.Name + "." + f.Name;
            if (skip.Contains(name)) { Skipped[name] = Skipped.GetValueOrDefault(name) + 1; continue; }
            Visit(f.GetValue(a), f.GetValue(b), path.Length > 300 ? path : path + "." + f.Name);
        }
    }
}