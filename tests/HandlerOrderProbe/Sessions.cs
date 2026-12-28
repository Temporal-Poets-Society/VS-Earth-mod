using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace EarthHandlerOrderProbe
{
    /// <summary>
    /// (SU-0013 B1, ruler change R2: Earth target.md 14.13) Same-process reload records. Off unless HANDLER_ORDER_SESSIONS is
    /// set, so the probe's records and tools/Test-PatchOrder.ps1's starts are unchanged.
    /// <para>With HANDLER_ORDER_SESSIONS=1, each world session of this process writes its own records:
    /// <c>handler-order-&lt;n&gt;.json</c> (server) and <c>handler-order-client-&lt;n&gt;.json</c>, n counting from 1 on each side.
    /// The records have a "session" number and a "state" block (<see cref="State"/>). The server is never stopped in this mode.
    /// The client writes its record HANDLER_ORDER_STATE_DELAY ms (default 5000) after its level is ready, so that what
    /// binds when the world's params arrive has bound; the server writes its own the same delay after the player is in, so
    /// in every session both sides are taken after the client's systems started (Codex's second G4 review: like with like).
    /// The weather's seasons line is recorded through the weather's own path at a fixed place and date ("seasonsReport",
    /// "weatherSeasonsReportBound"), not read from /earthweather's reply, which describes the moment the command ran.</para>
    /// <para>HANDLER_ORDER_RELOAD: the save files (full paths, separated by ;) of the sessions after the first. After writing
    /// its record the client leaves the world (the way AgentBridge's /leave does) and opens the next save in the same
    /// process (the way the world list does), until the list is done. tools/Test-SameProcessReload.ps1 checks the records.</para>
    /// </summary>
    static class Sessions
    {
        internal static bool On => Environment.GetEnvironmentVariable("HANDLER_ORDER_SESSIONS") == "1";

        static int serverSessions, clientSessions;
        internal static int NextServer() => Interlocked.Increment(ref serverSessions);
        internal static int NextClient() => Interlocked.Increment(ref clientSessions);

        /// <summary>The record file of a session: the side's usual file with "-n" before the extension.</summary>
        internal static string Numbered(string path, int session)
            => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileNameWithoutExtension(path) + "-" + session + Path.GetExtension(path));

        // an identity number for each object the probe sees (the roots), process-wide
        static readonly ConditionalWeakTable<object, object> ids = new();
        static int nextId;
        static int IdOf(object o) => (int)ids.GetValue(o, _ => Interlocked.Increment(ref nextId));

        /// <summary>
        /// The state Earth keeps across world sessions of one process, read by reflection (a member the build lacks is null,
        /// and the checker reports it as candidate-only): the climate lapse table, thunder's and snow light's process-wide
        /// patch state, the weather's, the world generation's instance and context, the world's root and its params-ready
        /// handlers, and the climate at eight fixed places on a fixed date. The server's model and column store expose stale
        /// objects or a stale live Fine binding across reloads.
        /// </summary>
        internal static JsonObject State(ICoreAPI api)
        {
            var o = new JsonObject();
            var earth = api.ModLoader.GetModSystem("EarthMap.EarthMapSystem");
            var asm = earth?.GetType().Assembly;
            Type T(string name) => asm?.GetType("EarthMap." + name);
            o["climateLapseActive"] = Static(T("ClimateLapse"), "Active") as bool?;
            o["climateLapseRealRain"] = Static(T("ClimateLapse"), "RealRainVertical") is object rr ? true : (Has(T("ClimateLapse"), "RealRainVertical") ? false : null);
            o["thunderUsers"] = Static(T("EarthThunder"), "users") as int?;
            o["thunderPatched"] = Has(T("EarthThunder"), "harmony") ? Static(T("EarthThunder"), "harmony") != null : null;
            o["thunderOn"] = SideInstance(T("EarthThunder"), api) is object th ? Member(th, "On") as bool? : null;
            o["snowLightPatched"] = Static(T("SnowMeltLight"), "patched") as bool?;
            o["snowLightOn"] = Static(T("SnowMeltLight"), "on") as bool?;
            o["weatherRainPatched"] = Static(T("EarthWeather"), "RainPatched") as bool?;
            o["weatherActive"] = Static(T("EarthWeather"), "Active") is IEnumerable active ? new JsonArray(active.Cast<object>().Select(a => (JsonNode)a?.ToString()).ToArray()) : null;
            o["weatherModel"] = SideInstance(T("EarthWeather"), api) is object w ? Member(w, "Model") != null : null;
            if (api.Side == EnumAppSide.Server)
            {
                var gen = api.ModLoader.GetModSystem("EarthMap.EarthWorldGen");
                o["worldGenInstanceIsThisSession"] = gen != null && ReferenceEquals(Static(T("EarthWorldGen"), "Instance"), gen);
                o["worldGenContextPublished"] = Has(T("WorldGenerationContext"), "Current") ? Static(T("WorldGenerationContext"), "Current") != null : null;
            }
            // the root (SU-0013 B1) where the build has one, and the params-ready handlers on the one list there is
            object root = earth == null ? null : Field(earth, "root");
            o["rootId"] = root == null ? null : IdOf(root);
            var ready = (root != null ? Field(root, "ParamsReady") : earth != null ? Field(earth, "ParamsReady") : null) as Delegate;
            o["paramsReadyHandlers"] = earth == null ? null : ready?.GetInvocationList().Length ?? 0;
            o["climate"] = Climate(api);
            if (api.Side == EnumAppSide.Server) O2State(api, T, o);
            if (api.Side == EnumAppSide.Server)
            {
                ColumnState(earth, T, o);
                var (bound, line) = WeatherSeasonsLine(api, SideInstance(T("EarthWeather"), api), earth);
                o["weatherSeasonsReportBound"] = bound;
                o["seasonsReport"] = line;
            }
            return o;
        }

        /// <summary>
        /// (SU-0013 O2, R-C: Earth target.md 15.12) The ground, rock and ore adapters' state, server side. An object is
        /// written as its identity number (0 when there is none), so the checker can tell a session's own object from one
        /// left by the session before; a flag as true or false. A member the build lacks writes null (not measured).
        /// <list type="bullet">
        /// <item>The three adapters' static instances against this session's mod systems: geology, ores, vanilla strata.</item>
        /// <item>The geology session and its ore layers; the layers' host-column store, its tables and rebuilt count (Fable's
        /// review of 15.15, finding 6: a new world's store; before O2-6 the layers' own fields, after it the store's).</item>
        /// <item>The ores' static session against the instance's current one (published together).</item>
        /// <item>Process-wide: the deposit depths' Active, the ground moisture's active world and its patch, the sea-level
        /// deposits' hook, and whether vanilla's province table is scaled and by what.</item>
        /// </list>
        /// </summary>
        static void O2State(ICoreAPI api, System.Func<string, Type> T, JsonObject o)
        {
            int Id(object x) => x == null ? 0 : IdOf(x);
            void Instance(string key, string type)
            {
                var t = T(type);
                var own = api.ModLoader.GetModSystem("EarthMap." + type);
                o[key + "Id"] = t == null ? null : Id(own);
                o[key + "InstanceIsThisSession"] = Has(t, "instance") ? own != null && ReferenceEquals(Static(t, "instance"), own) : null;
            }
            Instance("geology", "EarthGeology");
            Instance("ores", "EarthOres");
            Instance("vanillaStrata", "EarthVanillaStrata");
            var geology = api.ModLoader.GetModSystem("EarthMap.EarthGeology");
            object session = geology == null ? null : Field(geology, "session");
            object layers = geology == null ? null : Member(geology, "Layers");
            o["geologySessionId"] = geology == null ? null : Id(session);
            o["layersId"] = geology == null ? null : Id(layers);
            // the store: after O2-6 a field "store" of the layers (GroundHostColumns), before it the layers' own fields
            object store = layers == null ? null : Field(layers, "store") ?? layers;
            o["storeTables"] = layers == null ? 0 : Field(store, "tables") is ICollection c ? c.Count : null;
            o["storeRebuilt"] = layers == null ? 0
                : Member(store, "RebuiltCount") is long r1 ? r1 : Field(store, "tablesRebuilt") is long r2 ? r2 : null;
            var ores = api.ModLoader.GetModSystem("EarthMap.EarthOres");
            object oresSession = Static(T("EarthOres"), "session"), current = ores == null ? null : Field(ores, "current");
            o["oresSessionId"] = T("EarthOres") == null ? null : Id(oresSession);
            o["oresSessionState"] = ores == null || T("EarthOres") == null ? null
                : oresSession == null && current == null ? "inactive"
                : oresSession != null && ReferenceEquals(oresSession, current) ? "current" : "stale";
            o["depositDepthActive"] = Static(T("DepositDepth"), "Active") as bool?;
            o["sealevelHooked"] = Static(T("SealevelDeposits"), "Hooked") as bool?;
            // vanilla's province table as this session's world generators made it, and the scale Earth put on it (0: none)
            var provinces = HarmonyLib.AccessTools.TypeByName("Vintagestory.ServerMods.NoiseGeoProvince")?.GetField("provinces", Any)?.GetValue(null);
            var scaled = Static(T("EarthVanillaStrata"), "scaledProvinces");
            if (scaled == null || provinces == null) o["provincesScale"] = scaled == null ? null : "no provinces";
            else
            {
                var tryGet = scaled.GetType().GetMethod("TryGetValue");
                var args = new object[] { provinces, null };
                bool hit = (bool)tryGet.Invoke(scaled, args);
                o["provincesScale"] = hit && args[1] is StrongBox<double> box ? box.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "0";
            }
        }

        /// <summary>The server's model and its attached store, so reloads detect reused stores and stale Fine closures.
        /// Of binds on IFinalColumns only; a build without it writes null so an older base build still records.</summary>
        static void ColumnState(object earth, System.Func<string, Type> T, JsonObject o)
        {
            int Id(object x) => x == null ? 0 : IdOf(x);
            var property = earth?.GetType().GetProperty("Model", Any);
            object model = property?.GetValue(earth);
            o["terrainModelId"] = property == null ? null : Id(model);
            var stores = T("Core.ColumnStore");
            var terrain = T("Core.TerrainModel");
            var columns = T("Core.IFinalColumns");
            var matches = stores?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(m => m.Name == "Of" && m.GetParameters() is var p && p.Length == 1
                    && p[0].ParameterType == columns).ToArray();
            if (matches?.Length > 1) throw new InvalidOperationException("ColumnStore.Of has more than one supported signature");
            var of = matches?.SingleOrDefault();
            object store = model == null || of == null ? null : of.Invoke(null, new[] { model });
            o["columnStoreId"] = of == null ? null : Id(store);
            var fine = stores?.GetField("hasFine", Any);
            var hasFine = fine == null || store == null ? null : fine.GetValue(store) as System.Func<bool>;
            o["columnStoreHasFineIsThisModel"] = fine == null || store == null ? null
                : hasFine != null && hasFine() == (Member(model, "Fine") != null);
            // Today's EarthModelBuilder.Seal captures model directly. Inspect identity, since A and A again can give
            // identical Fine answers. A static callback or a closure without a model cannot supply this witness.
            var owners = new List<object>();
            object target = hasFine?.Target;
            if (target != null)
            {
                if (terrain.IsInstanceOfType(target)) owners.Add(target);
                for (var type = target.GetType(); type != null; type = type.BaseType)
                    foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        object value = field.GetValue(target);
                        if (terrain.IsInstanceOfType(value)) owners.Add(value);
                    }
            }
            o["columnStoreHasFineOwnerIsThisModel"] = owners.Count == 0 ? null
                : owners.All(owner => ReferenceEquals(owner, model));
        }

        /// <summary>
        /// (R2d, R2e: Codex's second G4 review) The seasons line /earthweather appends, taken through the path the build's weather
        /// command takes, with the command's other inputs pinned: the world's default spawn at sea level and day 100.5 of the
        /// calendar, not the player's place and the moment the command runs.
        /// <list type="bullet">
        /// <item>From B1: the weather's own seasonsReport delegate, which EarthMapSystem.Start hands it (EarthWeather.Wire).</item>
        /// <item>Before B1: what the command did, GetModSystem&lt;EarthMapSystem&gt;() through the weather's own api, then its
        /// SeasonsReport.</item>
        /// </list>
        /// "bound": that path exists and reaches this session's EarthMapSystem (null without a weather instance). The line's last
        /// clause, the live temperature's leftover, reads the climate now (EnumGetClimateMode.NowValues), so it is cut off at
        /// "; the live temperature". "error: ..." where the path is missing or threw.
        /// </summary>
        static (bool? bound, string line) WeatherSeasonsLine(ICoreAPI api, object weather, object earth)
        {
            if (weather == null || earth == null) return (null, null);
            System.Func<BlockPos, double, string> path = null;
            bool bound;
            if (weather.GetType().GetField("seasonsReport", Any) is FieldInfo field)
            {
                var d = field.GetValue(weather) as Delegate;
                path = d as System.Func<BlockPos, double, string>;
                bound = path != null && ReferenceEquals(d.Target, earth);
            }
            else
            {
                var weatherApi = Field(weather, "api") as ICoreAPI;
                var system = weatherApi?.ModLoader.GetModSystem("EarthMap.EarthMapSystem");
                var report = system?.GetType().GetMethod("SeasonsReport", Any, null, new[] { typeof(BlockPos), typeof(double) }, null);
                bound = report != null && ReferenceEquals(system, earth);
                if (report != null) path = (p, t) => (string)report.Invoke(system, new object[] { p, t });
            }
            if (path == null) return (bound, "error: the weather has no path to the seasons line");
            try
            {
                var spawn = api.World.DefaultSpawnPosition;
                if (spawn == null) return (bound, "error: no default spawn");
                string s = path(new BlockPos((int)spawn.X, api.World.SeaLevel, (int)spawn.Z), 100.5);
                int cut = s?.IndexOf("; the live temperature", StringComparison.Ordinal) ?? -1;
                return (bound, cut >= 0 ? s.Substring(0, cut) : s);
            }
            catch (Exception e) { return (bound, "error: " + (e is TargetInvocationException t ? t.InnerException ?? e : e).GetType().Name); }
        }

        /// <summary>GetClimateAt at eight fixed offsets from the world's default spawn, sea level, day 100.5, temperature and
        /// rainfall as the bits of their floats (null where the game has no reading; "error: ..." where it threw or the
        /// world has no default spawn yet). tools/Test-SameProcessReload.ps1 requires all eight to be readings.</summary>
        static JsonArray Climate(ICoreAPI api)
        {
            var list = new JsonArray();
            var spawn = api.World.DefaultSpawnPosition;
            int sea = api.World.SeaLevel;
            int[][] offsets = { new[] { 0, 0 }, new[] { 64, 0 }, new[] { -64, 0 }, new[] { 0, 64 }, new[] { 0, -64 }, new[] { 256, 256 }, new[] { -256, 256 }, new[] { 0, 512 } };
            foreach (var d in offsets)
            {
                JsonNode value = null;
                if (spawn == null) { list.Add(new JsonObject { ["dx"] = d[0], ["dz"] = d[1], ["reading"] = "error: no default spawn" }); continue; }
                var pos = new BlockPos((int)spawn.X + d[0], sea, (int)spawn.Z + d[1]);
                try
                {
                    var c = api.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, 100.5);
                    if (c != null)
                        value = new JsonObject
                        {
                            ["temperature"] = BitConverter.SingleToInt32Bits(c.Temperature).ToString("x8"),
                            ["rainfall"] = BitConverter.SingleToInt32Bits(c.Rainfall).ToString("x8"),
                        };
                }
                catch (Exception e) { value = "error: " + e.GetType().Name; }
                list.Add(new JsonObject { ["dx"] = d[0], ["dz"] = d[1], ["reading"] = value });
            }
            return list;
        }

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        static bool Has(Type t, string name) => t != null && (t.GetField(name, Any) != null || t.GetProperty(name, Any) != null);
        static object Static(Type t, string name)
        {
            if (t == null) return null;
            if (t.GetField(name, Any) is FieldInfo f && f.IsStatic) return f.GetValue(null);
            if (t.GetProperty(name, Any) is PropertyInfo p && p.GetMethod?.IsStatic == true) return p.GetValue(null);
            return null;
        }
        static object Field(object o, string name) => o?.GetType().GetField(name, Any)?.GetValue(o);
        static object Member(object o, string name)
            => o?.GetType().GetProperty(name, Any) is PropertyInfo p ? p.GetValue(o) : Field(o, name);
        /// <summary>The adapter's instance of this side (its static For(side)).</summary>
        static object SideInstance(Type t, ICoreAPI api)
            => t?.GetMethod("For", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(EnumAppSide) }, null)?.Invoke(null, new object[] { api.Side });

        /// <summary>(R2g) HANDLER_ORDER_PREPARE=1: the probe prepares a fixture world (tools/Start-ReloadBench.ps1 -PrepareWorlds)
        /// and records nothing.</summary>
        internal static bool Prepare => Environment.GetEnvironmentVariable("HANDLER_ORDER_PREPARE") == "1";

        /// <summary>
        /// (R2g, preparing a fixture world only, before any observed session) Vanilla opens its character dialog
        /// (GuiDialogCreateCharacter) for a player who has not chosen a character in the world, and pauses the single player
        /// game until it closes (CharacterSystem.Event_PlayerJoin). The probe confirms it as its Confirm button does
        /// (OnConfirm: the class shown; the server saves createCharacter, the class and the gear), so the world's player is
        /// complete, the bench saves the world, and no session of the reload sequence meets the dialog. For a minute after the
        /// level is ready, once a second, off the main thread (a paused game runs main-thread tasks: ClientMain.MainGameLoop).
        /// Logs one of "HANDLERORDER prepare: the character dialog confirmed" or "HANDLERORDER prepare: no character dialog".
        /// The bench keeps the world only on the server's own line (ReportCharacter), not on these.
        /// </summary>
        internal static void CompleteCharacter(ICoreClientAPI capi)
        {
            Task.Run(() =>
            {
                bool confirmed = false;
                for (int i = 0; i < 60 && !confirmed; i++)
                {
                    Thread.Sleep(1000);
                    using var done = new ManualResetEventSlim();
                    capi.Event.EnqueueMainThreadTask(() =>
                    {
                        try
                        {
                            foreach (var dialog in capi.Gui.OpenedGuis.ToArray())
                                if (dialog.GetType().Name == "GuiDialogCreateCharacter" && dialog.GetType().GetMethod("OnConfirm", Any, null, Type.EmptyTypes, null) is MethodInfo confirm)
                                {
                                    confirm.Invoke(dialog, null);
                                    confirmed = true;
                                    capi.Logger.Notification("HANDLERORDER prepare: the character dialog confirmed");
                                }
                        }
                        catch (Exception e) { capi.Logger.Error("HANDLERORDER prepare: confirming the character dialog failed: {0}", e); }
                        finally { try { done.Set(); } catch (ObjectDisposedException) { } }
                    }, "handlerorder-prepare");
                    done.Wait(5000);
                }
                if (!confirmed) capi.Logger.Notification("HANDLERORDER prepare: no character dialog");
            });
        }

        /// <summary>
        /// (R2h, preparing a fixture world, server side) Once a second from the player's join: when the server holds the
        /// player's completed character (its "createCharacter" mod data true, which CharacterSystem.onCharacterSelection sets
        /// on a confirmed selection, the flag that keeps the dialog shut in later sessions), it logs "HANDLERORDER prepare: the
        /// server holds the character of &lt;name&gt; (createCharacter true)" once and stops. tools/Start-ReloadBench.ps1
        /// keeps a prepared world only with this line, the server's own record of it, not the client's word. After two
        /// minutes without it: "HANDLERORDER prepare: the server holds no character after 120 s".
        /// </summary>
        internal static void ReportCharacter(Vintagestory.API.Server.ICoreServerAPI sapi)
        {
            sapi.Event.PlayerNowPlaying += player =>
            {
                int ticks = 0;
                long id = 0;
                id = sapi.Event.RegisterGameTickListener(_ =>
                {
                    ticks++;
                    bool done = false;
                    try { done = Vintagestory.API.Util.SerializerUtil.Deserialize(player.GetModdata("createCharacter"), false); } catch { }
                    if (done) sapi.Logger.Notification("HANDLERORDER prepare: the server holds the character of {0} (createCharacter true)", player.PlayerName);
                    else if (ticks >= 120) sapi.Logger.Notification("HANDLERORDER prepare: the server holds no character after 120 s");
                    else return;
                    sapi.Event.UnregisterGameTickListener(id);
                }, 1000);
            };
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> recorded = new();
        /// <summary>The client's record of the session is written (WatchPause stops watching).</summary>
        internal static void Recorded(int session) => recorded[session] = true;

        /// <summary>
        /// (R2g) Session mode: from the level ready until the session's client record is written (at most a minute past the
        /// state delay), the game's pause is read once a second off the main thread. Three seconds paused in a row, before the
        /// record, mark the session as paused: <c>handler-order-client-&lt;n&gt;.json.paused</c> beside the record, naming the
        /// dialogs open then. The probe closes and unpauses nothing (Codex's fourth G4 review: it must not change what it
        /// observes or heal a regression that leaves the game paused). tools/Start-ReloadBench.ps1 stops at the marker and
        /// tools/Test-SameProcessReload.ps1 fails the run (the reference's: cannot run).
        /// </summary>
        internal static void WatchPause(ICoreClientAPI capi, int session)
        {
            string path = Environment.GetEnvironmentVariable("HANDLER_ORDER_CLIENT_OUT");
            if (string.IsNullOrEmpty(path)) path = Path.Combine(capi.DataBasePath, "handler-order-client.json");
            string marker = Numbered(path, session) + ".paused";
            int delay = int.TryParse(Environment.GetEnvironmentVariable("HANDLER_ORDER_STATE_DELAY"), out int d) ? d : 5000;
            Task.Run(() =>
            {
                int paused = 0;
                for (int i = 0; i < delay / 1000 + 60 && !recorded.ContainsKey(session); i++)
                {
                    Thread.Sleep(1000);
                    paused = capi.IsGamePaused ? paused + 1 : 0;
                    if (paused < 3 || recorded.ContainsKey(session)) continue;
                    string open = "";
                    using (var done = new ManualResetEventSlim())
                    {
                        capi.Event.EnqueueMainThreadTask(() =>
                        {
                            try { open = string.Join(", ", capi.Gui.OpenedGuis.Select(g => g.GetType().FullName)); }
                            finally { try { done.Set(); } catch (ObjectDisposedException) { } }
                        }, "handlerorder-watchpause");
                        done.Wait(5000);
                    }
                    string text = $"session {session}: the game was paused for {paused} s before the record; dialogs open: {(open.Length > 0 ? open : "none")}";
                    try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(marker))); File.WriteAllText(marker, text + "\n"); } catch { }
                    capi.Logger.Warning("HANDLERORDER " + text + "; this session fails");
                    return;
                }
            });
        }

        /// <summary>
        /// The next save of HANDLER_ORDER_RELOAD after client session <paramref name="session"/>, opened in this process: leave the
        /// world on the main thread (ClientMain.DestroyGameSession, soft exit, as AgentBridge's /leave), wait for the main
        /// menu, then open the save (ScreenManager.ConnectToSingleplayer with the world list's arguments). False when the list
        /// is done.
        /// </summary>
        internal static bool ReloadNext(ICoreClientAPI capi, int session)
        {
            string[] plan = (Environment.GetEnvironmentVariable("HANDLER_ORDER_RELOAD") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (session > plan.Length) return false;
            string next = plan[session - 1];
            var lib = capi.World.GetType().Assembly;   // VintagestoryLib (ClientMain)
            var exitMode = lib.GetType("EnumExitMode");
            var destroy = capi.World.GetType().GetMethod("DestroyGameSession", new[] { typeof(bool), exitMode });
            var program = lib.GetType("Vintagestory.Client.ClientProgram");
            var screens = program.GetField("screenManager", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            var screenType = screens.GetType();
            var current = screenType.GetField("CurrentScreen", Any);
            var enqueue = screenType.GetMethod("EnqueueMainThreadTask", BindingFlags.Public | BindingFlags.Static);
            var connect = screenType.GetMethod("ConnectToSingleplayer");
            var settings = lib.GetType("Vintagestory.Client.NoObf.ClientSettings");
            var argsType = lib.GetType("Vintagestory.Common.StartServerArgs");
            capi.Logger.Notification("HANDLERORDER session {0} done; leaving to open {1}", session, next);
            capi.Event.EnqueueMainThreadTask(() => destroy.Invoke(capi.World, new[] { (object)false, Enum.Parse(exitMode, "SoftExit") }), "handlerorder");
            Task.Run(() =>
            {
                // the main menu: the running game's screen gone (two minutes at most)
                for (int i = 0; i < 1200; i++)
                {
                    Thread.Sleep(100);
                    if (current.GetValue(screens)?.GetType().Name == "GuiScreenMainRight") break;
                }
                var args = Activator.CreateInstance(argsType);
                // (DisabledMods and ClientModPaths are internal fields of StartServerArgs in game 1.22.7)
                argsType.GetField("SaveFileLocation", Any).SetValue(args, next);
                argsType.GetField("DisabledMods", Any).SetValue(args, settings.GetProperty("DisabledMods").GetValue(null));
                argsType.GetField("Language", Any).SetValue(args, settings.GetProperty("Language").GetValue(null));
                argsType.GetField("ClientModPaths", Any).SetValue(args, new List<string>((List<string>)settings.GetProperty("ModPaths").GetValue(null)));
                enqueue.Invoke(null, new object[] { (Action)(() => connect.Invoke(screens, new[] { args })) });
            });
            return true;
        }
    }
}
