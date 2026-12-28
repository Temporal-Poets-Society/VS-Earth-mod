using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>
    /// One of Earth's small embedded tables (data/&lt;name&gt;, compiled in as EarthMap.&lt;name&gt;): UTF-8 without a BOM, LF line
    /// ends and exactly one final newline, leading # comments, an exact header, then tab-separated rows of the header's field
    /// count. Numbers are finite and written as their shortest round-trip text. Every refusal is an InvalidDataException naming
    /// the file and line, raised when the table is read; there is no fallback. Each table maps its own fields and rows.
    /// </summary>
    public sealed class TsvTable
    {
        readonly string file;
        readonly string[] lines;
        readonly int header;
        int line;

        TsvTable(string file, string[] lines, int header)
        {
            this.file = file; this.lines = lines; this.header = header;
        }

        /// <summary>The embedded table <paramref name="name"/>, checked up to its header.</summary>
        public static TsvTable Open(string name, string header)
        {
            string file = "EarthMap." + name;
            InvalidDataException Error(int number, string message) => new($"{file}, line {number}: {message}");
            using Stream stream = typeof(TsvTable).Assembly.GetManifestResourceStream(file)
                ?? throw new FileNotFoundException($"embedded {file} (every project that compiles Earth's code embeds data/{name} under that name, as EarthMap.csproj does)");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            byte[] bytes = memory.ToArray();
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) throw Error(1, "UTF-8 BOM is not allowed");
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException e) { throw new InvalidDataException($"{file}, line 1: invalid UTF-8", e); }
            int cr = text.IndexOf('\r');
            if (cr >= 0)
            {
                int at = 1;
                for (int k = 0; k < cr; k++) if (text[k] == '\n') at++;
                throw Error(at, "carriage return is not allowed");
            }
            if (!text.EndsWith("\n", StringComparison.Ordinal) || text.EndsWith("\n\n", StringComparison.Ordinal)) throw Error(1, "the file must end with exactly one newline");
            string[] lines = text.Substring(0, text.Length - 1).Split('\n');
            int h = 0;
            while (h < lines.Length && lines[h].StartsWith('#')) h++;
            if (h == 0) throw Error(1, "the file must start with a comment");
            if (h == lines.Length) throw Error(lines.Length, "missing header");
            if (lines[h] != header) throw Error(h + 1, "wrong header");
            return new TsvTable(file, lines, h);
        }

        /// <summary>Every row's fields mapped in file order; <paramref name="map"/> refuses a row by throwing <see cref="Error"/>
        /// and leaves it out by returning null. A table without rows kept is refused.</summary>
        public T[] Rows<T>(Func<string[], T> map)
        {
            int count = lines[header].Split('\t').Length;
            var list = new List<T>();
            for (int k = header + 1; k < lines.Length; k++)
            {
                line = k + 1;
                if (lines[k].Length == 0 || lines[k].StartsWith('#')) throw Error("empty lines and comments are not allowed after the header");
                string[] fields = lines[k].Split('\t');
                if (fields.Length != count) throw Error($"expected {count} fields");
                T row = map(fields);
                if (row is not null) list.Add(row);
            }
            if (list.Count == 0) throw new InvalidDataException($"{file}, line {header + 2}: no rows");
            return list.ToArray();
        }

        /// <summary>The row being mapped is the table's last.</summary>
        public bool LastRow => line == lines.Length;

        /// <summary>A refusal of the row being mapped.</summary>
        public InvalidDataException Error(string message) => new($"{file}, line {line}: {message}");

        /// <summary>A name field, which may not be empty.</summary>
        public string Name(string token) => token.Length > 0 ? token : throw Error("empty name");

        /// <summary>A finite number in its shortest round-trip text.</summary>
        public double Number(string token)
        {
            if (token == "NaN") throw Error("NaN is not allowed");
            if (!double.TryParse(token, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double v))
                throw Error($"invalid number '{token}'");
            if (!double.IsFinite(v)) throw Error($"non-finite number '{token}'");
            if (v.ToString("R", CultureInfo.InvariantCulture) != token) throw Error($"non-canonical number '{token}'");
            return v;
        }
    }
}
