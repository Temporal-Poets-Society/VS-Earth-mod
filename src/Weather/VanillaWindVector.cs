using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading;
using EarthMap.Core;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Func4 = System.Func<double, double, double, bool, System.ValueTuple<double, double>>;
using Func3 = System.Func<double, double, double, System.ValueTuple<double, double>>;

namespace EarthMap
{
    /// <summary>
    /// The vanilla readers that take X of the wind as its strength, handed the vector's horizontal length instead (open sea
    /// contracts section 5), while Earth writes vanilla's wind as a vector. Read in 1.23's code first:
    ///  - <see cref="Shader"/>, client: DefaultShaderUniforms.Update, six reads of GlobalConstants.CurrentSurfaceWindSpeedClient.X
    ///    (the foliage wave counters, also in the retro branch, WindSpeed, the vanilla water's wave intensity);
    ///  - <see cref="Boat"/>, client and server: EntityBoat.updateBoatSway, GetWindSpeedAt(boat).X for how much a boat
    ///    sways (1.22.7 read CurrentWindSpeedClient.X in OnRenderFrame, on the client alone). The weather vane's
    ///    Atan2(X, Z) in OnRenderFrame is a direction and keeps the vector, so the vane turns with the wind.
    /// Exactly one mod may apply this, or the second takes the length of a length: the first sets each side's
    /// ObjectCache["seacontracts:vanillawind-vector"] to its mod ID, and Earth leaves that side alone when the key is there
    /// (Rough Seas patches the same readers). Other vanilla X readers (fruit-tree leaf fall, the calm-air gate of ambient
    /// particles) are not in the contract and stay as they are; the rest of vanilla already takes the wind as a vector or
    /// its length. Where a client reader is left alone (a game update changed it), Earth writes that client's wind in
    /// vanilla's own form, the strength in X (<see cref="ReadersTakeVector"/>, CR-W5); a server keeps the vector, which its
    /// other readers take as one, and only its boats' sway is then vanilla's east part.
    /// A Harmony patch is the process's: a single player's client and server share it, so a reader is taken out only when
    /// no side holds it any more.
    /// </summary>
    static class VanillaWindVector
    {
        public const string Key = "seacontracts:vanillawind-vector";
        const string HarmonyId = "earth.windvector";
        static readonly object gate = new object();
        static Harmony harmony;
        /// <summary>Readers patched now (empty when another mod holds the key or nothing went in).</summary>
        public static readonly List<string> Active = new List<string>();
        /// <summary>Whether every client reader takes the vector's length: Earth patched them all, or the mod that holds the
        /// key does it. False before, and after one was refused: EarthWeather.OnGetWindSpeed then writes the strength in X
        /// on the client (CR-W5).</summary>
        public static volatile bool ReadersTakeVector;

        /// <summary>One vanilla reader: where it is, the instruction that gives the wind, X of it, and what takes X's place.</summary>
        internal sealed class Reader
        {
            public string What;
            public bool Server;
            public Func<MethodInfo> Find;
            public System.Func<CodeInstruction, bool> Gives;
            public FieldInfo X;
            public MethodInfo Strength;
            public string Transpiler;
            /// <summary>The sides that hold this patch now.</summary>
            public readonly HashSet<EnumAppSide> Holders = new HashSet<EnumAppSide>();
            public MethodInfo Patched;
        }

        static readonly FieldInfo SurfaceWind = AccessTools.Field(typeof(GlobalConstants), nameof(GlobalConstants.CurrentSurfaceWindSpeedClient));
        static readonly MethodInfo WindAt = AccessTools.Method(typeof(IBlockAccessor), nameof(IBlockAccessor.GetWindSpeedAt), new[] { typeof(Vec3d) });

        internal static readonly Reader Shader = new Reader
        {
            What = "shader wind", Server = false,
            Find = () => AccessTools.Method(typeof(DefaultShaderUniforms), nameof(DefaultShaderUniforms.Update)),
            Gives = c => SurfaceWind != null && c.LoadsField(SurfaceWind),
            X = AccessTools.Field(typeof(Vec3f), nameof(Vec3f.X)),
            Strength = new System.Func<Vec3f, float>(Strength).Method,
            Transpiler = nameof(ShaderTranspiler),
        };

        internal static readonly Reader Boat = new Reader
        {
            What = "boat rocking", Server = true,
            Find = () => AccessTools.Method(typeof(EntityBoat), "updateBoatSway"),
            Gives = c => WindAt != null && c.Calls(WindAt),
            X = AccessTools.Field(typeof(Vec3d), nameof(Vec3d.X)),
            Strength = new System.Func<Vec3d, double>(Strength).Method,
            Transpiler = nameof(BoatTranspiler),
        };

        internal static readonly Reader[] Readers = { Shader, Boat };

        /// <summary>Hands this side's readers the wind's length (the shader on a client, the boats on both sides).</summary>
        public static void Apply(ICoreAPI api, ILogger log)
        {
            if (api == null) return;
            var side = api.Side;
            lock (api.ObjectCache)
            lock (gate)
            {
                var mine = Readers.Where(r => side == EnumAppSide.Client || r.Server).ToArray();
                if (mine.Any(r => r.Holders.Contains(side))) return;
                if (api.ObjectCache.TryGetValue(Key, out var who))
                {
                    log.Notification("Earth weather ({0}): {1} already hands vanilla's wind readers the wind vector's length; Earth leaves that to it.", side, who as string ?? "another mod");
                    if (side == EnumAppSide.Client) ReadersTakeVector = true;
                    return;
                }
                bool all = true;
                // (CR-W12) each reader is looked up inside Hold's try: an ambiguous match after a game update would otherwise
                // escape the one-second watch that calls this. Every one is tried, also when an earlier one is refused.
                foreach (var r in mine) all &= Hold(r, side, log);
                if (side == EnumAppSide.Client) ReadersTakeVector = all;
                if (mine.Any(r => r.Holders.Contains(side))) api.ObjectCache[Key] = WeatherContract.Owner;
            }
        }

        /// <summary>This side lets its readers go; a reader is unpatched when no side holds it (a single player's server must
        /// not take the client's out, nor the client the server's).</summary>
        public static void Remove(ICoreAPI api)
        {
            if (api == null) return;
            var side = api.Side;
            if (side == EnumAppSide.Client) ReadersTakeVector = false;
            lock (api.ObjectCache)
            lock (gate)
            {
                bool held = false;
                foreach (var r in Readers)
                {
                    if (!r.Holders.Remove(side)) continue;
                    held = true;
                    if (r.Holders.Count > 0 || r.Patched == null) continue;
                    harmony?.Unpatch(r.Patched, HarmonyPatchType.Transpiler, HarmonyId);
                    r.Patched = null;
                    Active.Remove(r.What);
                }
                if (held && api.ObjectCache.TryGetValue(Key, out var who) && who as string == WeatherContract.Owner) api.ObjectCache.Remove(Key);
            }
        }

        /// <summary>This side holds one reader, patching it if no side has yet, after checking its code still reads X of the
        /// wind as a strength (vanilla's code is looked at first, so a changed method is left alone rather than half
        /// patched). False when it is left alone.</summary>
        static bool Hold(Reader r, EnumAppSide side, ILogger log)
        {
            if (r.Patched != null) { r.Holders.Add(side); return true; }
            MethodInfo method = null;
            try
            {
                method = r.Find();
                if (method == null || r.X == null || r.Strength == null) throw new Exception("method or field not found");
                if (Reads(r) == 0) throw new Exception("it no longer reads the wind's X as its strength");
                harmony ??= new Harmony(HarmonyId);
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(VanillaWindVector), r.Transpiler));
                r.Patched = method;
                r.Holders.Add(side);
                Active.Add(r.What);
                return true;
            }
            catch (Exception e)
            {
                log.Warning(side == EnumAppSide.Client
                    ? "Earth weather: could not hand {0} the wind's strength ({1}): {2}; this client gets the wind as vanilla writes it, the strength alone (rain slants east, as in vanilla)"
                    : "Earth weather: could not hand {0} the wind's strength ({1}): {2}; on this server it reads the wind vector's east part",
                    method?.DeclaringType?.Name + "." + method?.Name, r.What, e.Message);
                return false;
            }
        }

        /// <summary>The vanilla strength a reader gets instead of X: the vector's horizontal length.</summary>
        public static float Strength(Vec3f v) => v == null ? 0f : WeatherContract.VanillaStrength(v.X, v.Z);

        /// <summary>The same for a <see cref="Vec3d"/> (GetWindSpeedAt's own answer).</summary>
        public static double Strength(Vec3d v) => v == null ? 0 : Math.Sqrt(v.X * v.X + v.Z * v.Z);

        /// <summary>How many reads the reader's transpiler would hand the length on this game (0 when its method is gone).</summary>
        internal static int Reads(Reader r)
        {
            var method = r.Find();
            if (method == null) return 0;
            StrengthForX(PatchProcessor.GetOriginalInstructions(method), r, out int reads);
            return reads;
        }

        /// <summary>Each X of the wind straight after the instruction that gives it becomes <see cref="Strength(Vec3f)"/> of
        /// it, except where the next few instructions give the wind again (a direction: Atan2(X, Z)).</summary>
        internal static List<CodeInstruction> StrengthForX(IEnumerable<CodeInstruction> instructions, Reader r, out int replaced)
        {
            var codes = new List<CodeInstruction>(instructions);
            replaced = 0;
            for (int i = 0; i + 1 < codes.Count; i++)
            {
                if (!r.Gives(codes[i]) || !codes[i + 1].LoadsField(r.X)) continue;
                bool direction = false;
                for (int k = i + 2; k < Math.Min(codes.Count, i + 5) && !direction; k++) direction = r.Gives(codes[k]);
                if (direction) continue;
                var old = codes[i + 1];
                codes[i + 1] = new CodeInstruction(OpCodes.Call, r.Strength).WithLabels(old.labels).WithBlocks(old.blocks);
                replaced++;
            }
            return codes;
        }

        static IEnumerable<CodeInstruction> ShaderTranspiler(IEnumerable<CodeInstruction> instructions) => StrengthForX(instructions, Shader, out _);

        static IEnumerable<CodeInstruction> BoatTranspiler(IEnumerable<CodeInstruction> instructions) => StrengthForX(instructions, Boat, out _);
    }
}
