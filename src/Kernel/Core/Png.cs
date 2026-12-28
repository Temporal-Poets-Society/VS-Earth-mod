using System;
using System.IO;
using System.IO.Compression;

namespace EarthMap.Core
{
    /// <summary>Minimal RGB PNG writer (no dependencies).</summary>
    public static class Png
    {
        public static void WriteRgb(string path, int w, int h, byte[] rgb)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            using var fs = File.Create(path);
            fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var ihdr = new byte[13];
            WriteBE(ihdr, 0, w);
            WriteBE(ihdr, 4, h);
            ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
            Chunk(fs, "IHDR", ihdr);
            // the compressed image goes out in IDAT chunks as it is made (no second copy of a large image in memory)
            using (var idat = new IdatStream(fs))
            using (var z = new ZLibStream(idat, CompressionLevel.Fastest, true))
            {
                for (int y = 0; y < h; y++)
                {
                    z.WriteByte(0);
                    z.Write(rgb, y * w * 3, w * 3);
                }
            }
            Chunk(fs, "IEND", Array.Empty<byte>());
        }

        /// <summary>Writes what it is given as IDAT chunks of up to 256 KiB.</summary>
        sealed class IdatStream : Stream
        {
            readonly Stream target;
            readonly byte[] buffer = new byte[256 * 1024];
            int used;
            public IdatStream(Stream target) { this.target = target; }
            public override void Write(byte[] data, int offset, int count) => Write(data.AsSpan(offset, count));
            public override void Write(ReadOnlySpan<byte> data)
            {
                while (data.Length > 0)
                {
                    int n = Math.Min(data.Length, buffer.Length - used);
                    data.Slice(0, n).CopyTo(buffer.AsSpan(used));
                    used += n;
                    data = data.Slice(n);
                    if (used == buffer.Length) Flush();
                }
            }
            public override void Flush()
            {
                if (used == 0) return;
                Chunk(target, "IDAT", buffer.AsSpan(0, used));
                used = 0;
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) Flush();
                base.Dispose(disposing);
            }
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
        }

        static void Chunk(Stream s, string type, ReadOnlySpan<byte> data)
        {
            var len = new byte[4];
            WriteBE(len, 0, data.Length);
            s.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(t);
            s.Write(data);
            uint crc = Crc(t, 0xFFFFFFFF);
            crc = Crc(data, crc) ^ 0xFFFFFFFF;
            var c = new byte[4];
            WriteBE(c, 0, (int)crc);
            s.Write(c);
        }

        static void WriteBE(byte[] b, int o, int v)
        {
            b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
        }

        static uint[] table;

        static uint Crc(ReadOnlySpan<byte> data, uint crc)
        {
            if (table == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                    t[n] = c;
                }
                table = t;
            }
            for (int i = 0; i < data.Length; i++) crc = table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }
    }
}
