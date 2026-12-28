
using System.Globalization;
using System.Reflection;
using System.Text;
using EarthMap.Probing;

namespace EarthRuler;

public enum Kind
{
    Double,
    Float,
    SignedInteger,
    UnsignedInteger,
    Bool,
    Hash,
}

public interface IValueSink
{
    void Column(string place, long x, long z);
    void Value(string measure, ulong bits, Kind kind);
}

public sealed class LevelAValueException : Exception
{
    public LevelAValueException(string message) : base(message) { }
}

sealed class LevelAValuesFormatException : Exception
{
    public LevelAValuesFormatException(string message) : base(message) { }
}

sealed class ValuesReproductionException : Exception
{
    public ValuesReproductionException(string path) : base("values do not reproduce level A: " + path) { }
}

public sealed class LevelAValuesWriter : IValueSink, IDisposable
{
    const int BufferSize = 65536;
    readonly string outputPath;
    readonly FileStream spool;
    readonly BinaryWriter body;
    readonly Dictionary<string, int> places = new(StringComparer.Ordinal);
    readonly Dictionary<string, (int Id, Kind Kind)> measures = new(StringComparer.Ordinal);
    bool complete;

    public LevelAValuesWriter(string path)
    {
        outputPath = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        spool = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize, FileOptions.DeleteOnClose);
        body = new BinaryWriter(new BufferedStream(spool, BufferSize), Encoding.UTF8, false);
    }

    public void Column(string place, long x, long z)
    {
        bool declare = !places.TryGetValue(place, out int id);
        if (declare)
        {
            id = places.Count;
            places.Add(place, id);
        }
        body.Write((byte)'C');
        body.Write(id);
        body.Write(x);
        body.Write(z);
        if (declare) body.Write(place);
    }

    public void Value(string measure, ulong bits, Kind kind)
    {
        if (!measures.TryGetValue(measure, out var declared))
        {
            declared = (measures.Count, kind);
            measures.Add(measure, declared);
            body.Write((byte)'D');
            body.Write(declared.Id);
            body.Write(measure);
            body.Write((byte)kind);
        }
        else if (declared.Kind != kind)
            throw new LevelAValueException("measure " + measure + " changes value kind from " + declared.Kind + " to " + kind);
        body.Write((byte)'V');
        body.Write(declared.Id);
        body.Write(bits);
    }

    public void Complete(IReadOnlyList<string> levelALines)
    {
        if (complete) throw new InvalidOperationException("the values recording is already complete");
        body.Flush();
        spool.Position = 0;
        try
        {
            using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize);
            using var gzip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.Fastest);
            using var buffered = new BufferedStream(gzip, BufferSize);
            using var header = new BinaryWriter(buffered, Encoding.UTF8, false);
            header.Write(LevelAValues.Magic);
            header.Write(LevelA.Version);
            header.Write(levelALines.Count);
            foreach (string line in levelALines) header.Write(line);
            spool.CopyTo(buffered, BufferSize);
            header.Flush();
            buffered.Flush();
            gzip.Flush();
            output.Flush();
            complete = true;
        }
        catch
        {
            if (File.Exists(outputPath)) File.Delete(outputPath);
            throw;
        }
    }

    public void Dispose() => body.Dispose();
}

enum ValuesRecordType
{
    Column,
    Declaration,
    Value,
}

sealed class MeasureState
{
    public readonly int Id;
    public readonly string Name;
    public readonly Kind Kind;
    public readonly Fnv Hash = new();
    public ulong PlaceHash;
    public long Count;

    public MeasureState(int id, string name, Kind kind)
    {
        Id = id;
        Name = name;
        Kind = kind;
    }
}

sealed class ValuesReader : IDisposable
{
    const int BufferSize = 65536;
    readonly BinaryReader input;
    readonly Dictionary<int, string> places = new();
    readonly Dictionary<int, MeasureState> measuresById = new();
    readonly Dictionary<string, MeasureState> measuresByName = new(StringComparer.Ordinal);
    string currentPlace;

    public readonly string Path;
    public readonly List<string> TextLines = new();
    public readonly List<MeasureState> Declarations = new();
    public ValuesRecordType RecordType { get; private set; }
    public string Place { get; private set; }
    public long X { get; private set; }
    public long Z { get; private set; }
    public int MeasureId { get; private set; }
    public string Measure { get; private set; }
    public Kind ValueKind { get; private set; }
    public ulong Bits { get; private set; }
    public MeasureState CurrentMeasure { get; private set; }

    public ValuesReader(string path)
    {
        Path = path;
        FileStream file = null;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
            var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
            input = new BinaryReader(new BufferedStream(gzip, BufferSize), Encoding.UTF8, false);
            if (input.ReadString() != LevelAValues.Magic) throw new LevelAValuesFormatException("unknown values recording version: " + path);
            int version = input.ReadInt32();
            if (version != LevelA.Version) throw new LevelAValuesFormatException("unknown level A version " + version + " in " + path);
            int count = input.ReadInt32();
            if (count < 0 || count > 1000000) throw new LevelAValuesFormatException("invalid level A header in " + path);
            for (int i = 0; i < count; i++) TextLines.Add(input.ReadString());
            if (TextLines.Count == 0 || TextLines[0] != "levela " + version)
                throw new LevelAValuesFormatException("the embedded level A version does not match " + path);
        }
        catch
        {
            if (input != null) input.Dispose();
            else file?.Dispose();
            throw;
        }
    }

    public bool Read()
    {
        byte tag;
        try { tag = input.ReadByte(); }
        catch (EndOfStreamException) { return false; }
        switch (tag)
        {
            case (byte)'C':
            {
                int id = input.ReadInt32();
                long x = input.ReadInt64();
                long z = input.ReadInt64();
                if (!places.TryGetValue(id, out string place))
                {
                    if (id < 0) throw new LevelAValuesFormatException("invalid place id in " + Path);
                    place = input.ReadString();
                    places.Add(id, place);
                }
                currentPlace = place;
                RecordType = ValuesRecordType.Column;
                Place = place;
                X = x;
                Z = z;
                return true;
            }
            case (byte)'D':
            {
                RequireColumn();
                int id = input.ReadInt32();
                string name = input.ReadString();
                var kind = (Kind)input.ReadByte();
                if (id < 0 || !LevelAValues.KnownKind(kind) || measuresById.ContainsKey(id) || measuresByName.ContainsKey(name))
                    throw new LevelAValuesFormatException("invalid measure declaration " + name + " in " + Path);
                var state = new MeasureState(id, name, kind);
                measuresById.Add(id, state);
                measuresByName.Add(name, state);
                Declarations.Add(state);
                RecordType = ValuesRecordType.Declaration;
                MeasureId = id;
                Measure = name;
                ValueKind = kind;
                CurrentMeasure = state;
                SetLocation();
                return true;
            }
            case (byte)'V':
            {
                RequireColumn();
                int id = input.ReadInt32();
                ulong bits = input.ReadUInt64();
                if (!measuresById.TryGetValue(id, out var state))
                    throw new LevelAValuesFormatException("value for an undeclared measure id " + id + " in " + Path);
                RecordType = ValuesRecordType.Value;
                MeasureId = id;
                Measure = state.Name;
                ValueKind = state.Kind;
                Bits = bits;
                CurrentMeasure = state;
                SetLocation();
                return true;
            }
            default:
                throw new LevelAValuesFormatException("unknown values record " + tag + " in " + Path);
        }
    }

    void RequireColumn()
    {
        if (currentPlace == null) throw new LevelAValuesFormatException("a value occurs before the first column in " + Path);
    }

    void SetLocation()
    {
        Place = currentPlace;
    }

    public string What() => RecordType switch
    {
        ValuesRecordType.Column => "column " + Place + " x=" + X.ToString(CultureInfo.InvariantCulture) + " z=" + Z.ToString(CultureInfo.InvariantCulture),
        ValuesRecordType.Declaration => "measure " + Measure + " " + ValueKind,
        ValuesRecordType.Value => "value " + Measure,
        _ => "unknown",
    };

    public void Dispose() => input.Dispose();
}

static partial class LevelAValues
{
    internal const string Magic = "levela-values 1";
    const int BufferSize = 65536;

    internal static Type ColumnRecordType()
    {
        var method = ModelType().GetMethod("GetColumn", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new[] { typeof(double), typeof(double) }, null);
        return method?.ReturnType ?? throw new LevelAValueException("cannot find TerrainModel.GetColumn in the measured EarthMap.dll");
    }

    internal static Type ClimateRecordType()
    {
        var model = ModelType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var property = model.GetProperty("Data", flags);
        var field = model.GetField("Data", flags);
        Type data = property?.PropertyType ?? field?.FieldType
            ?? throw new LevelAValueException("cannot find the climate data behind Probe.Climate in the measured EarthMap.dll");
        var method = data.GetMethod("SampleClimate", flags, null, new[] { typeof(double), typeof(double) }, null);
        return method?.ReturnType ?? throw new LevelAValueException("cannot find EarthData.SampleClimate in the measured EarthMap.dll");
    }

    static Type ModelType()
    {
        var model = typeof(Probe).GetField("model", BindingFlags.Instance | BindingFlags.NonPublic);
        return model?.FieldType ?? throw new LevelAValueException("cannot find the terrain model behind Probe.Column in the measured EarthMap.dll");
    }

    internal static IReadOnlyDictionary<string, Kind> FieldKinds(Type record)
    {
        var result = new Dictionary<string, Kind>(StringComparer.Ordinal);
        foreach (var field in record.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            if (result.ContainsKey(field.Name)) throw new LevelAValueException("cannot determine the value kind of field " + field.Name);
            result.Add(field.Name, KindOf(field.FieldType, "field " + field.Name));
        }
        return result;
    }

    internal static Kind ProbeReturnKind(string name)
    {
        var methods = typeof(Probe).GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(m => m.Name == name).ToArray();
        if (methods.Length != 1) throw new LevelAValueException("cannot determine the value kind of probe method " + name);
        return KindOf(methods[0].ReturnType, "probe method " + name);
    }

    static Kind KindOf(Type type, string member)
    {
        if (type == typeof(double)) return Kind.Double;
        if (type == typeof(float)) return Kind.Float;
        if (type.IsEnum || type == typeof(sbyte) || type == typeof(short) || type == typeof(int) || type == typeof(long)) return Kind.SignedInteger;
        if (type == typeof(byte) || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong) || type == typeof(char)) return Kind.UnsignedInteger;
        if (type == typeof(bool)) return Kind.Bool;
        throw new LevelAValueException("cannot determine the value kind of " + member + " of type " + type.FullName);
    }

    internal static bool KnownKind(Kind kind) => kind >= Kind.Double && kind <= Kind.Hash;

    public static int DiffCommand(string[] args)
    {
        if ((args.Length != 3 && args.Length != 5) || (args.Length == 5 && args[3] != "--expect"))
        {
            Console.WriteLine("usage: levela-diff <base .values.gz> <candidate .values.gz> <out folder> [--expect <file>]");
            return 2;
        }
        return Diff(args[0], args[1], args[2], args.Length == 5 ? args[4] : null);
    }

    public static int Diff(string baseFile, string candidateFile, string outFolder, string expectFile = null)
    {
        try
        {
            Directory.CreateDirectory(outFolder);
            using var outputLock = LockOutputFolder(outFolder);
            var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Path.GetFullPath(Path.Combine(outFolder, "values-diff.txt")),
                Path.GetFullPath(Path.Combine(outFolder, "values-summary.txt")),
                Path.GetFullPath(Path.Combine(outFolder, "text-diff.txt"))
            };
            string basePath = Path.GetFullPath(baseFile);
            string candidatePath = Path.GetFullPath(candidateFile);
            if (outputs.Contains(basePath)) throw new LevelAValuesFormatException("base: the recording must not be an output of this diff: " + basePath);
            if (outputs.Contains(candidatePath)) throw new LevelAValuesFormatException("candidate: the recording must not be an output of this diff: " + candidatePath);
            string expectPath = expectFile == null ? null : Path.GetFullPath(expectFile);
            if (expectPath != null)
            {
                if (outputs.Contains(expectPath) || string.Equals(expectPath, basePath, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(expectPath, candidatePath, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetDirectoryName(expectPath), Path.TrimEndingDirectorySeparator(Path.GetFullPath(outFolder)), StringComparison.OrdinalIgnoreCase))
                    throw new LevelAValuesFormatException("expect: the declaration must not be an output of this diff: " + expectPath);
            }
            // the identity checks need Windows, the ruler's pinned platform: elsewhere a declaration is
            // refused rather than accepted unchecked
            if (expectPath != null && !OperatingSystem.IsWindows())
                throw new LevelAValuesFormatException("expect: --expect needs Windows (its file identity checks); refused on " + Environment.OSVersion.Platform);
            using var expectStream = OperatingSystem.IsWindows() ? RefuseFileAliases(basePath, candidatePath, outFolder, outputs, expectPath) : null;
            Validate(baseFile);
            Validate(candidateFile);
            var expect = expectStream == null ? null : ReadExpect(expectStream);
            return DiffValidated(baseFile, candidateFile, outFolder, expect);
        }
        catch (ValuesReproductionException e)
        {
            Console.WriteLine(e.Message);
            return 2;
        }
        catch (Exception e) when (e is LevelAValuesFormatException || e is IOException || e is System.IO.InvalidDataException || e is UnauthorizedAccessException
            || e is ArgumentException || e is FormatException || e is OverflowException || e is NotSupportedException)
        {
            Console.WriteLine(e.Message);
            return 2;
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct WindowsFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateFileW", ExactSpelling = true,
        CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle OpenIdentityHandle(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out WindowsFileInformation information);

    static (uint Volume, uint High, uint Low) WindowsFileIdentity(string path, bool directory = false)
    {
        const uint genericRead = 0x80000000, shareReadWriteDelete = 7, openExisting = 3, backupSemantics = 0x02000000;
        using var handle = OpenIdentityHandle(path, genericRead, shareReadWriteDelete, IntPtr.Zero, openExisting,
            directory ? backupSemantics : 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new IOException("cannot read file identity: " + path,
                new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
        return WindowsFileIdentity(handle, path);
    }

    static (uint Volume, uint High, uint Low) WindowsFileIdentity(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path)
    {
        if (!GetFileInformationByHandle(handle, out var information))
            throw new IOException("cannot read file identity: " + path,
                new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
        return (information.VolumeSerialNumber, information.FileIndexHigh, information.FileIndexLow);
    }

    /// <summary>Refuses aliases of the recordings and outputs; with a declaration, opens it once (no writer may share it) and
    /// returns that stream: its identity is checked through the same handle the snapshot is then read from.</summary>
    static FileStream RefuseFileAliases(string basePath, string candidatePath, string outFolder, IEnumerable<string> outputs, string expectPath)
    {
        var outputIdentities = outputs.Where(File.Exists).Select(path => WindowsFileIdentity(path)).ToHashSet();
        var baseIdentity = WindowsFileIdentity(basePath);
        var candidateIdentity = WindowsFileIdentity(candidatePath);
        if (outputIdentities.Contains(baseIdentity))
            throw new LevelAValuesFormatException("base: the recording must not be an output of this diff: " + basePath);
        if (outputIdentities.Contains(candidateIdentity))
            throw new LevelAValuesFormatException("candidate: the recording must not be an output of this diff: " + candidatePath);
        if (expectPath == null) return null;
        string refusal = "expect: the declaration must not be an output of this diff: " + expectPath;
        // Check the parent first: an output-folder alias is refused even when the declaration does not exist yet.
        if (WindowsFileIdentity(Path.GetDirectoryName(expectPath), directory: true) == WindowsFileIdentity(outFolder, directory: true))
            throw new LevelAValuesFormatException(refusal);
        var stream = new FileStream(expectPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var expectIdentity = WindowsFileIdentity(stream.SafeFileHandle, expectPath);
        if (expectIdentity == baseIdentity || expectIdentity == candidateIdentity || outputIdentities.Contains(expectIdentity))
        {
            stream.Dispose();
            throw new LevelAValuesFormatException(refusal);
        }
        return stream;
    }

    static FileStream LockOutputFolder(string outFolder)
    {
        try
        {
            return new FileStream(Path.Combine(outFolder, ".levela-diff.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            throw new LevelAValuesFormatException("levela-diff: the output folder is in use by another run: " + outFolder);
        }
    }

    static void Validate(string path)
    {
        using var reader = new ValuesReader(path);
        while (reader.Read())
        {
            if (reader.RecordType != ValuesRecordType.Value) continue;
            var state = reader.CurrentMeasure;
            if (state.Kind == Kind.Hash) state.PlaceHash = reader.Bits;
            else state.Hash.Add(reader.Bits);
            state.Count++;
        }
        var actual = reader.Declarations.OrderBy(s => s.Name, StringComparer.Ordinal).Select(s =>
            "measure " + s.Name + " " + (s.Kind == Kind.Hash ? s.PlaceHash : s.Hash.H).ToString("X16") + " " + s.Count.ToString(CultureInfo.InvariantCulture)).ToArray();
        var expected = reader.TextLines.Where(l => l.StartsWith("measure ", StringComparison.Ordinal)).ToArray();
        bool hashCounts = reader.Declarations.All(s => s.Kind != Kind.Hash || s.Count == 1);
        if (!hashCounts || !actual.SequenceEqual(expected, StringComparer.Ordinal)) throw new ValuesReproductionException(path);
    }

    sealed class Expect
    {
        public List<string> Text;
        public List<string> Values;
    }

    internal const string ExpectFormOnly = "expect: only the value-by-value form (values-diff.txt) declares a difference; values-summary.txt is display-only";

    sealed class Mismatch
    {
        public string Expected;
        public string Actual;
    }

    static Expect ReadExpect(FileStream declaration)
    {
        // (reviewer finding 9) a gate declares a fix's difference value by value: optional "text " lines, then only "value "
        // lines (none: no value difference expected). The summary's counts would pass any changes of any size at any column
        // of a place, so a summary line, a total line or any other line refuses the file (exit 2).
        var text = new List<string>();
        var valueLines = new List<string>();
        bool values = false;
        using var reader = new StreamReader(declaration, System.Text.Encoding.UTF8, true, 4096, leaveOpen: true);
        for (string line; (line = reader.ReadLine()) != null;)
        {
            if (!values && line.StartsWith("text ", StringComparison.Ordinal)) { text.Add(line); continue; }
            if (line.StartsWith("value ", StringComparison.Ordinal)) { values = true; valueLines.Add(line); continue; }
            throw new LevelAValuesFormatException(ExpectFormOnly);
        }
        return new Expect { Text = text, Values = valueLines };
    }

    internal static Action<string> AfterValuesWritten;

    static int DiffValidated(string baseFile, string candidateFile, string outFolder, Expect expect)
    {
        using var a = new ValuesReader(baseFile);
        using var b = new ValuesReader(candidateFile);
        string valuesPath = Path.Combine(outFolder, "values-diff.txt");
        string summaryPath = Path.Combine(outFolder, "values-summary.txt");
        string textPath = Path.Combine(outFolder, "text-diff.txt");
        var text = HeaderDifferences(a.TextLines, b.TextLines).ToList();
        WriteLines(textPath, text);

        var summary = new SortedDictionary<(string Measure, string Place), SummaryCount>(Comparer<(string Measure, string Place)>.Create((x, y) =>
        {
            int byMeasure = string.Compare(x.Measure, y.Measure, StringComparison.Ordinal);
            return byMeasure != 0 ? byMeasure : string.Compare(x.Place, y.Place, StringComparison.Ordinal);
        }));
        var total = new SummaryCount();
        var first20 = new List<string>();
        long changed = 0;
        string structure = null;
        Mismatch valueMismatch = null;
        using (var values = NewTextWriter(valuesPath))
        {
            while (true)
            {
                bool hasA = a.Read(), hasB = b.Read();
                if (!hasA || !hasB)
                {
                    if (hasA != hasB) structure = "structure at " + Location(a, b) + ": base " + (hasA ? a.What() : "end") + " | candidate " + (hasB ? b.What() : "end");
                    break;
                }
                if (a.RecordType != b.RecordType)
                {
                    structure = "structure at " + Location(a, b) + ": base " + a.What() + " | candidate " + b.What();
                    break;
                }
                if (a.RecordType == ValuesRecordType.Column)
                {
                    if (a.Place != b.Place || a.X != b.X || a.Z != b.Z)
                    {
                        structure = "structure at " + Location(a, b) + ": base " + a.What() + " | candidate " + b.What();
                        break;
                    }
                    continue;
                }
                if (a.Measure != b.Measure || (a.RecordType == ValuesRecordType.Declaration && a.ValueKind != b.ValueKind))
                {
                    structure = "structure at " + Location(a, b) + ": base " + a.What() + " | candidate " + b.What();
                    break;
                }
                if (a.RecordType != ValuesRecordType.Value || a.Bits == b.Bits) continue;
                string direction = Direction(a.Bits, b.Bits, a.ValueKind);
                string line = "value " + a.Measure + " | " + a.Place + " x=" + a.X.ToString(CultureInfo.InvariantCulture) + " z=" + a.Z.ToString(CultureInfo.InvariantCulture)
                    + " | " + FormatValue(a.Bits, a.ValueKind) + " -> " + FormatValue(b.Bits, a.ValueKind) + " | " + direction;
                values.WriteLine(line);
                if (expect != null && valueMismatch == null)
                {
                    string expectedLine = changed < expect.Values.Count ? expect.Values[(int)changed] : null;
                    if (expectedLine != line) valueMismatch = new Mismatch { Expected = expectedLine, Actual = line };
                }
                if (first20.Count < 20) first20.Add(line);
                changed++;
                var key = (a.Measure, a.Place);
                if (!summary.TryGetValue(key, out var count)) summary.Add(key, count = new SummaryCount());
                count.Add(direction);
                total.Add(direction);
            }
        }

        AfterValuesWritten?.Invoke(valuesPath);

        using (var output = NewTextWriter(summaryPath))
        {
            foreach (var pair in summary)
            {
                string line = "summary " + pair.Key.Measure + " | " + pair.Key.Place + " | " + pair.Value.Text();
                output.WriteLine(line);
                Console.WriteLine(line);
            }
            string totalLine = "total " + total.Text();
            output.WriteLine(totalLine);
            Console.WriteLine(totalLine);
        }
        foreach (string line in first20) Console.WriteLine(line);
        if (structure != null) Console.WriteLine(structure);

        bool expectedMatch = false;
        if (expect != null && structure == null)
        {
            if (valueMismatch == null && changed < expect.Values.Count)
                valueMismatch = new Mismatch { Expected = expect.Values[(int)changed], Actual = null };
            var textMismatch = FirstMismatch(expect.Text, text);
            expectedMatch = changed == expect.Values.Count && valueMismatch == null && textMismatch == null;
            if (expectedMatch) Console.WriteLine("EXPECTED difference matches");
            else
            {
                if (textMismatch != null) PrintMismatch("text", textMismatch);
                if (valueMismatch != null) PrintMismatch("values", valueMismatch);
            }
        }
        if (structure != null) Console.WriteLine("RESULT structure differs");
        else if (changed == 0 && text.Count == 0) Console.WriteLine("RESULT same");
        else Console.WriteLine("RESULT " + changed.ToString(CultureInfo.InvariantCulture) + " values differ");
        if (structure != null) return 1;
        if (expect != null) return expectedMatch ? 0 : 1;
        return changed == 0 && text.Count == 0 ? 0 : 1;
    }

    static string Location(ValuesReader a, ValuesReader b)
    {
        var at = a.Place != null ? a : b;
        if (at.Place == null) return "<start> x=0 z=0";
        return at.Place + " x=" + at.X.ToString(CultureInfo.InvariantCulture) + " z=" + at.Z.ToString(CultureInfo.InvariantCulture);
    }

    static IEnumerable<string> HeaderDifferences(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var left = a.Where(l => !l.StartsWith("measure ", StringComparison.Ordinal)).ToArray();
        var right = b.Where(l => !l.StartsWith("measure ", StringComparison.Ordinal)).ToArray();
        for (int i = 0; i < Math.Max(left.Length, right.Length); i++)
        {
            string x = i < left.Length ? left[i] : "<end>";
            string y = i < right.Length ? right[i] : "<end>";
            if (x != y) yield return "text " + x + " -> " + y;
        }
    }

    static string FormatValue(ulong bits, Kind kind) => kind switch
    {
        Kind.Double => BitConverter.Int64BitsToDouble((long)bits).ToString("R", CultureInfo.InvariantCulture) + " [" + bits.ToString("X16") + "]",
        Kind.Float => BitConverter.Int32BitsToSingle((int)(uint)bits).ToString("R", CultureInfo.InvariantCulture) + " [" + ((uint)bits).ToString("X8") + "]",
        Kind.SignedInteger => ((long)bits).ToString(CultureInfo.InvariantCulture),
        Kind.UnsignedInteger => bits.ToString(CultureInfo.InvariantCulture),
        Kind.Bool => bits == 0 ? "false" : "true",
        Kind.Hash => bits.ToString("X16"),
        _ => throw new LevelAValuesFormatException("unknown value kind " + kind),
    };

    static string Direction(ulong oldBits, ulong newBits, Kind kind)
    {
        switch (kind)
        {
            case Kind.Double:
            {
                double oldValue = BitConverter.Int64BitsToDouble((long)oldBits);
                double newValue = BitConverter.Int64BitsToDouble((long)newBits);
                return FloatingDirection(double.IsNaN(oldValue), double.IsNaN(newValue), oldValue.CompareTo(newValue));
            }
            case Kind.Float:
            {
                float oldValue = BitConverter.Int32BitsToSingle((int)(uint)oldBits);
                float newValue = BitConverter.Int32BitsToSingle((int)(uint)newBits);
                return FloatingDirection(float.IsNaN(oldValue), float.IsNaN(newValue), oldValue.CompareTo(newValue));
            }
            case Kind.SignedInteger:
            {
                long oldValue = (long)oldBits, newValue = (long)newBits;
                return oldValue < newValue ? "up" : oldValue > newValue ? "down" : "bits";
            }
            case Kind.UnsignedInteger:
                return oldBits < newBits ? "up" : oldBits > newBits ? "down" : "bits";
            case Kind.Bool:
                if (oldBits == 0 && newBits != 0) return "false->true";
                if (oldBits != 0 && newBits == 0) return "true->false";
                return "changed";
            case Kind.Hash:
                return "changed";
            default:
                throw new LevelAValuesFormatException("unknown value kind " + kind);
        }
    }

    static string FloatingDirection(bool oldNan, bool newNan, int comparison)
    {
        if (oldNan && newNan) return "bits";
        if (oldNan) return "from-nan";
        if (newNan) return "to-nan";
        return comparison < 0 ? "up" : comparison > 0 ? "down" : "bits";
    }

    sealed class SummaryCount
    {
        long changed, up, down, other;
        public void Add(string direction)
        {
            changed++;
            if (direction == "up") up++;
            else if (direction == "down") down++;
            else other++;
        }
        public string Text() => "changed " + changed.ToString(CultureInfo.InvariantCulture) + " up " + up.ToString(CultureInfo.InvariantCulture)
            + " down " + down.ToString(CultureInfo.InvariantCulture) + " other " + other.ToString(CultureInfo.InvariantCulture);
    }

    static Mismatch FirstMismatch(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        for (int i = 0; i < Math.Max(expected.Count, actual.Count); i++)
        {
            string oldLine = i < expected.Count ? expected[i] : null;
            string newLine = i < actual.Count ? actual[i] : null;
            if (oldLine != newLine) return new Mismatch { Expected = oldLine, Actual = newLine };
        }
        return null;
    }

    static void PrintMismatch(string what, Mismatch mismatch)
    {
        Console.WriteLine("EXPECT " + what + " mismatch");
        Console.WriteLine("expected " + (mismatch.Expected ?? "<end>"));
        Console.WriteLine("actual " + (mismatch.Actual ?? "<end>"));
    }

    static StreamWriter NewTextWriter(string path)
    {
        var writer = new StreamWriter(path, false, new UTF8Encoding(false), BufferSize);
        writer.NewLine = "\n";
        return writer;
    }

    static void WriteLines(string path, IEnumerable<string> lines)
    {
        using var writer = NewTextWriter(path);
        foreach (string line in lines) writer.WriteLine(line);
    }
}

static partial class LevelAValues
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

    sealed class SyntheticRecording : IValueSink, IDisposable
    {
        readonly LevelAValuesWriter writer;
        readonly SortedDictionary<string, MeasureState> measures = new(StringComparer.Ordinal);

        public SyntheticRecording(string path) => writer = new LevelAValuesWriter(path);
        public void Column(string place, long x, long z) => writer.Column(place, x, z);

        public void Value(string measure, ulong bits, Kind kind)
        {
            writer.Value(measure, bits, kind);
            if (!measures.TryGetValue(measure, out var state))
            {
                state = new MeasureState(measures.Count, measure, kind);
                measures.Add(measure, state);
            }
            if (kind == Kind.Hash) state.PlaceHash = bits;
            else state.Hash.Add(bits);
            state.Count++;
        }

        public void Complete(bool tampered = false)
        {
            var lines = new List<string> { "levela " + LevelA.Version, "model synthetic" };
            lines.AddRange(measures.Values.Select(s => "measure " + s.Name + " " + (s.Kind == Kind.Hash ? s.PlaceHash : s.Hash.H).ToString("X16")
                + " " + s.Count.ToString(CultureInfo.InvariantCulture)));
            lines.Add("inputs 0 " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Array.Empty<byte>())));
            if (tampered)
            {
                int index = lines.FindIndex(l => l.StartsWith("measure ", StringComparison.Ordinal));
                string[] parts = lines[index].Split(' ');
                parts[2] = parts[2] == "0000000000000000" ? "FFFFFFFFFFFFFFFF" : "0000000000000000";
                lines[index] = string.Join(" ", parts);
            }
            writer.Complete(lines);
        }

        public void Dispose() => writer.Dispose();
    }

    static string OneValue(string path, string measure, Kind kind, ulong bits, bool extra = false, bool tampered = false)
    {
        using var recording = new SyntheticRecording(path);
        recording.Column("P", 10, 20);
        recording.Value(measure, bits, kind);
        if (extra) recording.Value(measure, bits + 1, kind);
        recording.Complete(tampered);
        return path;
    }

    static (int Exit, string Output) Capture(Func<int> action)
    {
        var previous = Console.Out;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(output);
            return (action(), output.ToString());
        }
        finally
        {
            Console.SetOut(previous);
        }
    }

    static string[] OutputLines(string output) => output.Replace("\r", "", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    static string LastOutputLine(string output) => OutputLines(output).LastOrDefault() ?? "";
    static bool HasOutputLine(string output, string line) => OutputLines(output).Contains(line, StringComparer.Ordinal);
    static string JoinForTable(IEnumerable<string> lines) => string.Join("\\n", lines);

    public static int SelfTest(string workFolder)
    {
        Directory.CreateDirectory(workFolder);
        var results = new List<(string Case, string Expected, string Got, bool Pass)>();
        void Case(string name, string expected, Func<(string Got, bool Pass)> test)
        {
            try
            {
                var result = test();
                results.Add((name, expected, result.Got, result.Pass));
            }
            catch (Exception e)
            {
                results.Add((name, expected, e.GetType().Name + ": " + e.Message.Split('\n')[0], false));
            }
        }

        Case("same", "exit 0; RESULT same; no value lines", () =>
        {
            string folder = Path.Combine(workFolder, "same");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            string[] summary = File.ReadAllLines(Path.Combine(folder, "out", "values-summary.txt"));
            bool pass = run.Exit == 0 && values.Length == 0 && summary.SequenceEqual(new[] { "total changed 0 up 0 down 0 other 0" })
                && File.ReadAllLines(Path.Combine(folder, "out", "text-diff.txt")).Length == 0 && LastOutputLine(run.Output) == "RESULT same";
            return ("exit " + run.Exit + "; " + LastOutputLine(run.Output) + "; value lines " + values.Length, pass);
        });

        const string oneUp = "value sample.double | P x=10 z=20 | 1 [3FF0000000000000] -> 1.0000000000000002 [3FF0000000000001] | up";
        const string oneUpSummary = "summary sample.double | P | changed 1 up 1 down 0 other 0";
        Case("one-up", "exit 1; " + oneUp, () =>
        {
            string folder = Path.Combine(workFolder, "one-up");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            string[] summary = File.ReadAllLines(Path.Combine(folder, "out", "values-summary.txt"));
            bool pass = run.Exit == 1 && values.SequenceEqual(new[] { oneUp }) && summary.SequenceEqual(new[] { oneUpSummary, "total changed 1 up 1 down 0 other 0" })
                && LastOutputLine(run.Output) == "RESULT 1 values differ";
            return ("exit " + run.Exit + "; " + JoinForTable(values), pass);
        });

        const string oneDown = "value sample.int | P x=10 z=20 | 7 -> 6 | down";
        Case("one-down", "exit 1; " + oneDown, () =>
        {
            string folder = Path.Combine(workFolder, "one-down");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.int", Kind.SignedInteger, 7);
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.int", Kind.SignedInteger, 6);
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            string[] summary = File.ReadAllLines(Path.Combine(folder, "out", "values-summary.txt"));
            bool pass = run.Exit == 1 && values.SequenceEqual(new[] { oneDown })
                && summary.SequenceEqual(new[] { "summary sample.int | P | changed 1 up 0 down 1 other 0", "total changed 1 up 0 down 1 other 0" })
                && LastOutputLine(run.Output) == "RESULT 1 values differ";
            return ("exit " + run.Exit + "; " + JoinForTable(values), pass);
        });

        const string zeroSign = "value sample.double | P x=10 z=20 | 0 [0000000000000000] -> -0 [8000000000000000] | bits";
        Case("zero-sign", "exit 1; " + zeroSign, () =>
        {
            string folder = Path.Combine(workFolder, "zero-sign");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, 0);
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, 0x8000000000000000);
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            string[] summary = File.ReadAllLines(Path.Combine(folder, "out", "values-summary.txt"));
            bool pass = run.Exit == 1 && values.SequenceEqual(new[] { zeroSign })
                && summary.SequenceEqual(new[] { "summary sample.double | P | changed 1 up 0 down 0 other 1", "total changed 1 up 0 down 0 other 1" })
                && LastOutputLine(run.Output) == "RESULT 1 values differ";
            return ("exit " + run.Exit + "; " + JoinForTable(values), pass);
        });

        const string extraStructure = "structure at P x=10 z=20: base end | candidate value sample.double";
        Case("extra-value", "exit 1; " + extraStructure, () =>
        {
            string folder = Path.Combine(workFolder, "extra-value");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0), extra: true);
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            bool pass = run.Exit == 1 && values.Length == 0 && HasOutputLine(run.Output, extraStructure) && LastOutputLine(run.Output) == "RESULT structure differs";
            return ("exit " + run.Exit + "; " + (HasOutputLine(run.Output, extraStructure) ? extraStructure : LastOutputLine(run.Output)), pass);
        });

        Case("tampered", "exit 2; values do not reproduce level A", () =>
        {
            string folder = Path.Combine(workFolder, "tampered");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0), tampered: true);
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string exact = "values do not reproduce level A: " + a;
            bool pass = run.Exit == 2 && run.Output.Trim() == exact;
            return ("exit " + run.Exit + "; " + run.Output.Trim(), pass);
        });

        Case("expect-match", "exit 0; EXPECTED difference matches", () =>
        {
            string folder = Path.Combine(workFolder, "expect-match");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string expect = Path.Combine(folder, "expect.txt");
            File.WriteAllText(expect, oneUp + "\n");
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out"), expect));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            bool pass = run.Exit == 0 && values.SequenceEqual(new[] { oneUp }) && HasOutputLine(run.Output, "EXPECTED difference matches")
                && LastOutputLine(run.Output) == "RESULT 1 values differ";
            return ("exit " + run.Exit + "; " + (HasOutputLine(run.Output, "EXPECTED difference matches") ? "EXPECTED difference matches" : LastOutputLine(run.Output)), pass);
        });

        Case("expect-mismatch", "exit 1; expected down, actual up", () =>
        {
            string folder = Path.Combine(workFolder, "expect-mismatch");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string expect = Path.Combine(folder, "expect.txt");
            string wrong = oneUp[..^2] + "down";
            File.WriteAllText(expect, wrong + "\n");
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out"), expect));
            string[] values = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt"));
            bool pass = run.Exit == 1 && values.SequenceEqual(new[] { oneUp }) && HasOutputLine(run.Output, "EXPECT values mismatch")
                && HasOutputLine(run.Output, "expected " + wrong) && HasOutputLine(run.Output, "actual " + oneUp) && LastOutputLine(run.Output) == "RESULT 1 values differ";
            return ("exit " + run.Exit + "; " + (HasOutputLine(run.Output, "EXPECT values mismatch") ? "EXPECT values mismatch; expected down; actual up" : LastOutputLine(run.Output)), pass);
        });

        Case("expect-is-output", "first exit 1; second exit 2; declaration refused", () =>
        {
            string folder = Path.Combine(workFolder, "expect-is-output");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string outFolder = Path.Combine(folder, "out");
            var first = Capture(() => Diff(a, b, outFolder));
            string expect = Path.Combine(outFolder, "values-diff.txt");
            var run = Capture(() => Diff(a, b, outFolder, expect));
            string refusal = "expect: the declaration must not be an output of this diff: " + Path.GetFullPath(expect);
            bool pass = first.Exit == 1 && run.Exit == 2 && run.Output.Trim() == refusal;
            return ("first exit " + first.Exit + "; second exit " + run.Exit + "; " + LastOutputLine(run.Output), pass);
        });

        Case("expect-held-open", "exit 0; the declaration cannot be rewritten during the run", () =>
        {
            string folder = Path.Combine(workFolder, "expect-held-open");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string expect = Path.Combine(folder, "expect.txt");
            File.WriteAllText(expect, oneUp + "\n");
            bool writeRefused = false;
            var previousHook = AfterValuesWritten;
            try
            {
                AfterValuesWritten = _ => { try { File.WriteAllText(expect, "value tampered\n"); } catch (IOException) { writeRefused = true; } };
                var run = Capture(() => Diff(a, b, Path.Combine(folder, "out"), expect));
                bool pass = writeRefused && run.Exit == 0 && HasOutputLine(run.Output, "EXPECTED difference matches");
                return ("exit " + run.Exit + "; write refused " + writeRefused, pass);
            }
            finally { AfterValuesWritten = previousHook; }
        });

        Case("expect-reread-race", "exit 1; expected down, actual up despite overwritten output", () =>
        {
            string folder = Path.Combine(workFolder, "expect-reread-race");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string expect = Path.Combine(folder, "expect.txt");
            string wrong = oneUp[..^2] + "down";
            File.WriteAllText(expect, wrong + "\n");
            bool hookRan = false;
            var previousHook = AfterValuesWritten;
            try
            {
                AfterValuesWritten = path => { File.WriteAllText(path, wrong + "\n"); hookRan = true; };
                var run = Capture(() => Diff(a, b, Path.Combine(folder, "out"), expect));
                bool overwritten = File.ReadAllLines(Path.Combine(folder, "out", "values-diff.txt")).SequenceEqual(new[] { wrong });
                bool pass = hookRan && overwritten && run.Exit == 1 && HasOutputLine(run.Output, "EXPECT values mismatch")
                    && HasOutputLine(run.Output, "expected " + wrong) && HasOutputLine(run.Output, "actual " + oneUp)
                    && LastOutputLine(run.Output) == "RESULT 1 values differ";
                return ("exit " + run.Exit + "; hook " + hookRan + "; overwritten " + overwritten + "; "
                    + (HasOutputLine(run.Output, "EXPECT values mismatch") ? "EXPECT values mismatch; expected down; actual up" : LastOutputLine(run.Output)), pass);
            }
            finally { AfterValuesWritten = previousHook; }
        });

        Case("expect-hardlink", "first exit 1; second exit 2; declaration refused", () =>
        {
            string folder = Path.Combine(workFolder, "expect-hardlink");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string outFolder = Path.Combine(folder, "out");
            var first = Capture(() => Diff(a, b, outFolder));
            string expect = Path.Combine(folder, "expect-link.txt");
            if (!CreateHardLink(expect, Path.Combine(outFolder, "values-diff.txt"), IntPtr.Zero))
                throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            var run = Capture(() => Diff(a, b, outFolder, expect));
            string refusal = "expect: the declaration must not be an output of this diff: " + Path.GetFullPath(expect);
            bool pass = first.Exit == 1 && run.Exit == 2 && run.Output.Trim() == refusal;
            return ("first exit " + first.Exit + "; second exit " + run.Exit + "; " + LastOutputLine(run.Output), pass);
        });

        Case("expect-junction", "first exit 1; second exit 2; missing declaration exit 2; both refused", () =>
        {
            string folder = Path.Combine(workFolder, "expect-junction");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string outFolder = Path.Combine(folder, "out");
            Directory.CreateDirectory(outFolder);
            string junction = Path.Combine(folder, "out-junction");
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string argument in new[] { "/c", "mklink", "/J", junction, outFolder }) start.ArgumentList.Add(argument);
            using (var process = System.Diagnostics.Process.Start(start))
            {
                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0) throw new IOException("mklink /J failed: " + output + error);
            }
            try
            {
                string missingExpect = Path.Combine(junction, "not-created.txt");
                var missing = Capture(() => Diff(a, b, outFolder, missingExpect));
                string missingRefusal = "expect: the declaration must not be an output of this diff: " + Path.GetFullPath(missingExpect);
                bool parentRefused = missing.Exit == 2 && missing.Output.Trim() == missingRefusal
                    && !File.Exists(Path.Combine(outFolder, "values-diff.txt")) && !File.Exists(Path.Combine(outFolder, "values-summary.txt"))
                    && !File.Exists(Path.Combine(outFolder, "text-diff.txt"));
                var first = Capture(() => Diff(a, b, outFolder));
                string expect = Path.Combine(junction, "values-diff.txt");
                var run = Capture(() => Diff(a, b, outFolder, expect));
                string refusal = "expect: the declaration must not be an output of this diff: " + Path.GetFullPath(expect);
                bool pass = first.Exit == 1 && run.Exit == 2 && run.Output.Trim() == refusal && parentRefused;
                return ("first exit " + first.Exit + "; second exit " + run.Exit + "; " + LastOutputLine(run.Output)
                    + "; missing declaration exit " + missing.Exit + "; parent refused " + parentRefused, pass);
            }
            finally { Directory.Delete(junction); }
        });

        Case("output-locked", "exit 2; output folder in use", () =>
        {
            string folder = Path.Combine(workFolder, "output-locked");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            string outFolder = Path.Combine(folder, "out");
            Directory.CreateDirectory(outFolder);
            using var outputLock = new FileStream(Path.Combine(outFolder, ".levela-diff.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            var run = Capture(() => Diff(a, b, outFolder));
            string refusal = "levela-diff: the output folder is in use by another run: " + outFolder;
            bool pass = run.Exit == 2 && run.Output.Trim() == refusal
                && !File.Exists(Path.Combine(outFolder, "values-diff.txt")) && !File.Exists(Path.Combine(outFolder, "values-summary.txt"))
                && !File.Exists(Path.Combine(outFolder, "text-diff.txt"));
            return ("exit " + run.Exit + "; " + LastOutputLine(run.Output), pass);
        });

        Case("expect-summary-refused", "exit 2; " + ExpectFormOnly, () =>
        {
            string folder = Path.Combine(workFolder, "expect-summary-refused");
            string a = OneValue(Path.Combine(folder, "base.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0));
            string b = OneValue(Path.Combine(folder, "candidate.values.gz"), "sample.double", Kind.Double, (ulong)BitConverter.DoubleToInt64Bits(1.0) + 1);
            var first = Capture(() => Diff(a, b, Path.Combine(folder, "out")));
            string expect = Path.Combine(folder, "expect.txt");
            File.Copy(Path.Combine(folder, "out", "values-summary.txt"), expect, true);
            var run = Capture(() => Diff(a, b, Path.Combine(folder, "out2"), expect));
            bool pass = first.Exit == 1 && run.Exit == 2 && run.Output.Trim() == ExpectFormOnly;
            return ("exit " + run.Exit + "; " + run.Output.Trim(), pass);
        });

        Console.WriteLine("case\texpected\tgot\tPASS");
        foreach (var result in results) Console.WriteLine(result.Case + "\t" + result.Expected + "\t" + result.Got + "\t" + (result.Pass ? "PASS" : "FAIL"));
        return results.All(r => r.Pass) ? 0 : 1;
    }
}
