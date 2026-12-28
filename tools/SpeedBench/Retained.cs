using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>Bytes a root keeps alive, by walking its references. An object reached twice counts for the first root asked;
/// sizes are the 64-bit runtime's (16 bytes of header, 8 more for an array's length).</summary>
sealed class Retained
{
    readonly HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Type, (FieldInfo[] Refs, long Size)> layouts = new();
    readonly Dictionary<Type, int> sizes = new();
    readonly Stack<object> todo = new();
    readonly List<object> held = new();

    /// <summary>Whether callbacks are followed too. Off, they are kept for <see cref="Held"/>: a callback of one part usually
    /// reaches the whole model.</summary>
    public bool Delegates;

    public long Held(Dictionary<Type, long> byType)
    {
        long sum = 0;
        foreach (object d in held.ToArray()) sum += Of(d, byType);
        return sum;
    }

    public long Of(object root, Dictionary<Type, long> byType = null)
    {
        long sum = 0;
        Push(root);
        while (todo.Count > 0)
        {
            object o = todo.Pop();
            var t = o.GetType();
            long size;
            if (o is string s) size = 22 + 2L * s.Length;
            else if (o is Array a)
            {
                var et = t.GetElementType();
                size = 24 + (long)a.Length * (et.IsValueType ? SizeOf(et) : 8);
                if (!et.IsValueType || Refs(et).Length > 0) foreach (object e in a) Visit(e);
            }
            else
            {
                var (refs, fields) = Layout(t);
                size = 16 + fields;
                foreach (var f in refs) Visit(f.GetValue(o));
            }
            size = (size + 7) & ~7;
            sum += size;
            if (byType != null) byType[t] = byType.GetValueOrDefault(t) + size;
        }
        return sum;
    }

    // a reference is pushed; a struct with references inside is walked in place
    void Visit(object v)
    {
        if (v == null) return;
        var t = v.GetType();
        if (!t.IsValueType) { Push(v); return; }
        foreach (var f in Refs(t)) Visit(f.GetValue(v));
    }

    void Push(object o)
    {
        if (o == null || o is MemberInfo || o is Assembly || o is Thread || o is Module || o is Pointer) return;
        if (o is Delegate && !Delegates) { held.Add(o); return; }
        if (seen.Add(o)) todo.Push(o);
    }

    FieldInfo[] Refs(Type t) => t.IsPrimitive || t.IsEnum ? Array.Empty<FieldInfo>() : Layout(t).Refs;

    (FieldInfo[] Refs, long Size) Layout(Type t)
    {
        if (layouts.TryGetValue(t, out var l)) return l;
        layouts[t] = (Array.Empty<FieldInfo>(), 0);
        var refs = new List<FieldInfo>();
        long size = 0;
        for (var b = t; b != null && b != typeof(object) && b != typeof(ValueType); b = b.BaseType)
            foreach (var f in b.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                var ft = f.FieldType;
                if (ft.IsPointer || ft.IsFunctionPointer || ft.IsByRefLike || ft == typeof(IntPtr) || ft == typeof(UIntPtr)) { size += 8; continue; }
                size += ft.IsValueType ? SizeOf(ft) : 8;
                if (!ft.IsValueType || Refs(ft).Length > 0) refs.Add(f);
            }
        return layouts[t] = (refs.ToArray(), size);
    }

    static readonly MethodInfo sizeOf = typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf));
    int SizeOf(Type t) => sizes.TryGetValue(t, out int n) ? n : sizes[t] = (int)sizeOf.MakeGenericMethod(t).Invoke(null, null);
}
