using System.IO.Compression;
using EarthMap.Core;

namespace GroundCheck;

/// <summary>World maps of today's ground (dry land, no relief): the main class of the top metre below the topsoil, the
/// topsoil's fertility, and the loose cover's thickness. Equirectangular, 84° N to 56° S, one pixel per step.</summary>
static class Maps
{
    static readonly Dictionary<string, (byte R, byte G, byte B)> ClassColour = new()
    {
        [Classes.Peat] = (90, 60, 40), [Classes.Clay] = (200, 90, 70), [Classes.Silt] = (230, 200, 120), [Classes.Sand] = (245, 230, 160),
        [Classes.Gravel] = (160, 160, 160), [Classes.Till] = (120, 140, 180), [Classes.Colluvium] = (170, 140, 110),
        [Classes.Weathered] = (190, 150, 90), [Classes.Laterite] = (170, 60, 30), [Classes.Calcrete] = (235, 235, 220),
        [Classes.Gypsum] = (250, 250, 250), [Classes.Salt] = (255, 255, 255), [Classes.Ash] = (80, 80, 80),
        [Classes.Bedrock] = (60, 60, 70), [Classes.Topsoil] = (100, 140, 60), ["topsoil only"] = (255, 0, 255),
    };
    static readonly (byte, byte, byte)[] FertilityColour = { (200, 170, 120), (150, 150, 80), (90, 140, 60), (40, 100, 40), (20, 50, 20) };

    public static int Run(World w, string outDir, double step)
    {
        Directory.CreateDirectory(outDir);
        int width = (int)Math.Round(360 / step), height = (int)Math.Round((84 + 56) / step);
        var cls = new byte[height, width * 3]; var fert = new byte[height, width * 3]; var cover = new byte[height, width * 3];
        // 10° blocks, as the ground tiles are cut, so each block's tiles are unpacked once
        var blocks = new List<(int Row0, int X0)>();
        int per = (int)Math.Round(10 / step);
        for (int r0 = 0; r0 < height; r0 += per) for (int x0 = 0; x0 < width; x0 += per) blocks.Add((r0, x0));
        Parallel.ForEach(blocks, blk =>
        {
            for (int row = blk.Row0; row < Math.Min(height, blk.Row0 + per); row++)
            for (int x = blk.X0; x < Math.Min(width, blk.X0 + per); x++)
            {
                double lat = 84 - (row + 0.5) * step, lon = -180 + (x + 0.5) * step;
                (byte, byte, byte) sea = (30, 50, 90);
                var place = w.PlaceAt(lat, lon, false);
                var p = w.Build(lat, lon, place);
                (byte, byte, byte) c1 = sea, c2 = sea, c3 = sea;
                if (p != null)
                {
                    string main = p.MainClass(0, 1, Classes.Topsoil) ?? "topsoil only";
                    c1 = ClassColour.TryGetValue(main, out var cc) ? cc : ((byte)255, (byte)0, (byte)255);
                    c2 = FertilityColour[p.Fertility + 1];
                    double m = Math.Min(p.CoverMetres, 1000);
                    byte v = (byte)Math.Clamp(Math.Log10(1 + m) / 3 * 255, 0, 255);
                    c3 = (v, (byte)(255 - v), (byte)(v / 2));
                }
                Put(cls, row, x, c1); Put(fert, row, x, c2); Put(cover, row, x, c3);
            }
        });
        Png(Path.Combine(outDir, "ground-class-top-metre.png"), cls, width, height);
        Png(Path.Combine(outDir, "ground-topsoil.png"), fert, width, height);
        Png(Path.Combine(outDir, "ground-cover-thickness.png"), cover, width, height);
        File.WriteAllText(Path.Combine(outDir, "legend.txt"),
            "ground-class-top-metre.png: main class of the top metre below the topsoil. " + string.Join(", ", ClassColour.Select(k => $"{k.Key} rgb{k.Value}")) + "; sea or no data rgb(30,50,90)\n" +
            "ground-topsoil.png: none rgb(200,170,120), very low (150,150,80), low (90,140,60), medium (40,100,40), high (20,50,20)\n" +
            "ground-cover-thickness.png: loose cover over bedrock, log scale from 0 m (green) to 1000 m (red)\n" +
            $"dry land only, no relief, preset {w.Preset}, ground rules {w.GroundRules}, step {step} degrees\n");
        Console.WriteLine($"maps written to {outDir} ({width} x {height})");
        return 0;
    }

    static void Put(byte[,] img, int row, int x, (byte R, byte G, byte B) c) { img[row, 3 * x] = c.R; img[row, 3 * x + 1] = c.G; img[row, 3 * x + 2] = c.B; }

    static void Png(string path, byte[,] rgb, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                var line = new byte[width * 3];
                Buffer.BlockCopy(rgb, y * width * 3, line, 0, line.Length);
                z.Write(line);
            }
        using var f = File.Create(path);
        f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, width); BE(ihdr, 4, height); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(f, "IHDR", ihdr); Chunk(f, "IDAT", raw.ToArray()); Chunk(f, "IEND", Array.Empty<byte>());
    }

    static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        Buffer.BlockCopy(data, 0, td, 4, data.Length);
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
    }

    static readonly uint[] table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc(byte[] b)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte x in b) c = table[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
