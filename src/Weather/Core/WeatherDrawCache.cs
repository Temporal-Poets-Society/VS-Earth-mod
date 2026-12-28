using System;
using System.Collections.Generic;
using EarthMap.Core;

namespace EarthMap
{
    /// <summary>
    /// (ER-03, ER-12; EA-0078, EA-0086) What the game asks of Earth's weather many times over for the same answer, kept a
    /// moment per thread: the fog at the player (for four regions every frame), each cloud tile's cover (hundreds a pass on
    /// the cloud thread), each region's wind at one game hour (every region every tick, four per windmill or butterfly
    /// lookup), the hail at the player (four regions a client tick). The fog and the cloud tiles are only drawn, so they may
    /// be up to <see cref="DrawHours"/> old (about a second of play at the default speed); the region wind and the hail
    /// are kept only for the exact same hour and place, so they are the model's answer bit for bit. A new model (a world
    /// change, a rebuild) misses everything; the maps keep the model's number, not the model, and are emptied when another
    /// model asks, so a world that is left isn't kept alive (CR-D10).
    /// </summary>
    static class WeatherDrawCache
    {
        /// <summary>How old drawn fog and cloud cover may be (game hours).</summary>
        public const double DrawHours = 0.02;
        /// <summary>How far the player may move before the fog is worked out again: blocks sideways, metres of the ground under them.</summary>
        const double FogMetres = 2;
        /// <summary>(EA-0476) How the fog drawn follows the fog at the player, in real seconds: two thirds of a change in this
        /// time. A cloudburst's edge is some 10 blocks wide, so on foot the land would go white in two seconds.</summary>
        const double FogEaseSeconds = 3;
        /// <summary>No easing after a jump of more blocks than this between two frames, or a longer break in drawing (s): the fog
        /// of the new place is there at once.</summary>
        const double FogJumpBlocks = 64, FogBreakSeconds = 5;

        struct Fog { public long Model; public double Hours, X, Z, Metres; public WeatherFog Value; }
        struct Drawn { public long Model, Ms; public double X, Z; public WeatherFog Value; }
        struct Timed { public long Model; public double Hours, Value; }
        struct Hail { public long Model; public double Hours, X, Z, Metres, Value; }

        [ThreadStatic] static Fog fog;
        [ThreadStatic] static Drawn drawn;
        [ThreadStatic] static Dictionary<long, Timed> tiles, winds;
        [ThreadStatic] static Hail hail;

        static long Key(int a, int b) => ((long)a << 32) | (uint)b;

        [ThreadStatic] static long forModel;

        /// <summary>Empties this thread's maps when a different model asks than the one they were filled for.</summary>
        static void For(WeatherModel m)
        {
            if (forModel == m.Id) return;
            forModel = m.Id;
            tiles?.Clear(); winds?.Clear();
            fog = default;
            drawn = default;
            hail = default;
        }

        /// <summary>The fog at one place (the player) for drawing.</summary>
        public static WeatherFog FogAt(WeatherModel m, double x, double z, double hours, double metres)
        {
            For(m);
            ref var e = ref fog;
            if (e.Model == m.Id && Math.Abs(hours - e.Hours) <= DrawHours && Math.Abs(x - e.X) <= FogMetres && Math.Abs(z - e.Z) <= FogMetres && Math.Abs(metres - e.Metres) <= FogMetres)
                return e.Value;
            var v = m.FogAt(x, z, hours, metres);
            e = new Fog { Model = m.Id, Hours = hours, X = x, Z = z, Metres = metres, Value = v };
            return v;
        }

        /// <summary>(EA-0476) The fog to draw now at the player: <see cref="FogAt"/>, followed over <see cref="FogEaseSeconds"/>.
        /// <paramref name="ms"/>: the client's running milliseconds; the same moment gives the same fog (vanilla asks for four
        /// regions a frame).</summary>
        public static WeatherFog DrawnFog(WeatherModel m, double x, double z, double hours, double metres, long ms)
        {
            var now = FogAt(m, x, z, hours, metres);
            ref var d = ref drawn;
            double seconds = (ms - d.Ms) / 1000.0;
            if (d.Model != m.Id || seconds < 0 || seconds > FogBreakSeconds || Math.Abs(x - d.X) > FogJumpBlocks || Math.Abs(z - d.Z) > FogJumpBlocks)
                d.Value = now;
            else
            {
                double step = 1 - PortableMath.Exp(-seconds / FogEaseSeconds);
                d.Value.Ground += (now.Ground - d.Value.Ground) * step;
                d.Value.Air += (now.Air - d.Value.Air) * step;
                // a layer that thins out keeps its height
                if (now.Ground > 0) d.Value.Sea = now.Sea;
            }
            d.Model = m.Id; d.Ms = ms; d.X = x; d.Z = z;
            return d.Value;
        }

        /// <summary>The cloud cover of one cloud tile (centre x, z) for drawing.</summary>
        public static double CloudCoverAt(WeatherModel m, int tileX, int tileZ, double x, double z, double hours)
        {
            For(m);
            var map = tiles ??= new Dictionary<long, Timed>();
            long k = Key(tileX, tileZ);
            if (map.TryGetValue(k, out var e) && e.Model == m.Id && Math.Abs(hours - e.Hours) <= DrawHours) return e.Value;
            if (map.Count > 65536) map.Clear();
            double v = m.CloudCover(x, z, hours);
            map[k] = new Timed { Model = m.Id, Hours = hours, Value = v };
            return v;
        }

        /// <summary>A weather region's wind strength at its centre (x, z), kept for the exact same game hour only.</summary>
        public static double RegionWindAt(WeatherModel m, int regionX, int regionZ, double x, double z, double hours)
        {
            For(m);
            var map = winds ??= new Dictionary<long, Timed>();
            long k = Key(regionX, regionZ);
            if (map.TryGetValue(k, out var e) && e.Model == m.Id && e.Hours == hours) return e.Value;
            if (map.Count > 4096) map.Clear();
            double v = m.WindAt(x, z, hours, false).Strength;
            map[k] = new Timed { Model = m.Id, Hours = hours, Value = v };
            return v;
        }

        /// <summary>The hail at one place and hour (the player), kept for the exact same arguments only.</summary>
        public static double HailAt(WeatherModel m, double x, double z, double hours, double metres)
        {
            For(m);
            ref var e = ref hail;
            if (e.Model == m.Id && e.Hours == hours && e.X == x && e.Z == z && e.Metres == metres) return e.Value;
            double v = m.HailAt(x, z, hours, metres);
            e = new Hail { Model = m.Id, Hours = hours, X = x, Z = z, Metres = metres, Value = v };
            return v;
        }
    }
}
