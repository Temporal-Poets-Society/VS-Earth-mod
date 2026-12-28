using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthHandlerOrderProbe
{
    /// <summary>
    /// (SU-0013 phase 0, plan 5.4) Test-only server mod: once the game runs, writes the live order of every world generation
    /// handler (per world type and pass, with what each one wraps), the mod systems' start order, and every Harmony patch
    /// in the process (target, kind, owner id, priority, index, before and after lists, the patch method), as JSON, then stops
    /// the server. It reads only: it changes no handler and patches nothing, so the world it watches is generated as without it.
    /// <para>Output: HANDLER_ORDER_OUT (a file path), else <c>&lt;data path&gt;/handler-order.json</c>. HANDLER_ORDER_STOP (seconds)
    /// stops the server that long after the game runs (default 3, 0 keeps it running). Log lines start with "HANDLERORDER".</para>
    /// <para>Run it beside Earth through tools/Start-HeadlessEarth.ps1 (the server starts of tools/Test-PatchOrder.ps1).</para>
    /// <para>(SU-0013, the patch-order test before the weather pilot) Each patch kind also has its run order as Harmony
    /// resolves it (PatchProcessor.GetSortedPatchMethods: priority, before and after, then index). On a client (a game on the
    /// AgentBridge bench, the fourth start of tools/Test-PatchOrder.ps1) it records the client's mod systems and every
    /// Harmony patch once the level is ready, to HANDLER_ORDER_CLIENT_OUT or <c>&lt;data path&gt;/handler-order-client.json</c>,
    /// and stops nothing.</para>
    /// <para>Probe 4: the client record also names the EarthMap.dll and package it ran (earthDllSha256, earthPackageSha256).</para>
    /// <para>Probe 5 (SU-0013 B1, R2): same-process reload records, off unless HANDLER_ORDER_SESSIONS=1 (Sessions.cs).</para>
    /// <para>Known gaps: only the standard and superflat world types; not OnMapRegionNeighborsLoaded nor the server's
    /// SpecialHooks; wrappers are followed through their delegate fields to depth four, multicast invocation lists are not
    /// expanded; Harmony patches are listed by index (insertion order) with priority, before and after, not in the order
    /// Harmony resolves them to run; one world's settings.</para>
    /// </summary>
    public class HandlerOrderProbe : ModSystem
    {
        ICoreServerAPI api;

        /// <summary>After every other system (Earth's SelfTest is 1.5, the latest vanilla ones about 1e9).</summary>
        public override double ExecuteOrder() => 1e10;
        public override bool ShouldLoad(EnumAppSide side) => true;

        public override void StartClientSide(ICoreClientAPI capi)
        {
            capi.Event.LevelFinalize += () =>
            {
                // (R2g) preparing a fixture world (tools/Start-ReloadBench.ps1 -PrepareWorlds): no record; the player's
                // character is completed, so no observed session opens vanilla's character dialog
                if (Sessions.Prepare) { Sessions.CompleteCharacter(capi); return; }
                if (!Sessions.On) { WriteClient(capi, 0); return; }
                // (R2) session mode: the record a moment after the level is ready, then the next save of the reload plan
                int session = Sessions.NextClient();
                // (R2g, Codex's fourth G4 review: the probe changes nothing it observes) a game paused before the record, as
                // vanilla's character dialog pauses it, writes no record: the probe marks the session as paused and the
                // bench and the checker fail it; nothing is closed or unpaused here (Sessions.WatchPause)
                Sessions.WatchPause(capi, session);
                int delay = int.TryParse(Environment.GetEnvironmentVariable("HANDLER_ORDER_STATE_DELAY"), out int d) ? d : 5000;
                capi.Event.RegisterCallback(_ =>
                {
                    WriteClient(capi, session);
                    // the weather's own report of the session (its seasons line among them) into the client's chat log, which
                    // tools/Start-ReloadBench.ps1 keeps; then, after the reply, the next save
                    capi.SendChatMessage("/earthweather");
                    capi.Event.RegisterCallback(__ =>
                    {
                        try { if (!Sessions.ReloadNext(capi, session)) capi.Logger.Notification("HANDLERORDER reload plan done after session {0}", session); }
                        catch (Exception e) { capi.Logger.Error("HANDLERORDER reload failed after session {0}: {1}", session, e); }
                    }, 3000);
                }, delay);
            };
        }

        /// <summary>The client record (session 0: the usual single record).</summary>
        static void WriteClient(ICoreClientAPI capi, int session)
        {
            try
            {
                var root = new JsonObject
                {
                    ["probe"] = "tests/HandlerOrderProbe 5",
                    ["side"] = "client",
                    ["runId"] = Environment.GetEnvironmentVariable("HANDLER_ORDER_RUN_ID") ?? "",
                    // (Codex's second review, bypass 2) the build this client ran, which tools/Test-PatchOrder.ps1
                    // requires to be the candidate's
                    ["earthDllSha256"] = EarthDllHash(capi),
                    ["earthPackageSha256"] = PackageManifest(capi, out int clientFiles),
                    ["earthPackageFiles"] = clientFiles,
                    ["game"] = Vintagestory.API.Config.GameVersion.OverallVersion,
                    ["mods"] = new JsonArray(capi.ModLoader.Mods.OrderBy(m => m.Info.ModID, StringComparer.Ordinal)
                        .Select(m => (JsonNode)new JsonObject { ["id"] = m.Info.ModID, ["version"] = m.Info.Version, ["file"] = Path.GetFileName(m.SourcePath) }).ToArray()),
                    ["modSystems"] = ModSystems(capi, EnumAppSide.Client),
                    ["harmony"] = Harmony(),
                };
                if (session > 0) { root["session"] = session; root["state"] = Sessions.State(capi); }
                string path = Environment.GetEnvironmentVariable("HANDLER_ORDER_CLIENT_OUT");
                if (string.IsNullOrEmpty(path)) path = Path.Combine(capi.DataBasePath, "handler-order-client.json");
                if (session > 0) path = Sessions.Numbered(path, session);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
                if (session > 0) Sessions.Recorded(session);
                capi.Logger.Notification("HANDLERORDER client record written to {0}", path);
            }
            catch (Exception e) { capi.Logger.Error("HANDLERORDER client record failed: {0}", e); }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            this.api = api;
            // (R2g) preparing a fixture world: no server record, and the server is not stopped (the bench saves and leaves).
            // (R2h) The server says when it holds the player's completed character (Sessions.ReportCharacter), the evidence
            // the bench requires before it keeps the world.
            if (Sessions.Prepare) { Sessions.ReportCharacter(api); return; }
            if (Sessions.On)
            {
                // (R2d, Codex's second G4 review of B1) session mode records the server where the client records itself: after
                // the client has started (its systems' StartClientSide put in their process-wide patches, e.g. the season
                // tint's, which outlive the session), HANDLER_ORDER_STATE_DELAY ms after the
                // player is in. At RunGame the first session would lack the client's patches the third already has.
                bool recorded = false;
                int delay = int.TryParse(Environment.GetEnvironmentVariable("HANDLER_ORDER_STATE_DELAY"), out int d) ? d : 5000;
                api.Event.PlayerNowPlaying += _ =>
                {
                    if (recorded) return;
                    recorded = true;
                    api.Event.RegisterCallback(__ =>
                    {
                        try { Record(); }
                        catch (Exception e) { api.Logger.Error("HANDLERORDER failed: {0}", e); }
                    }, delay);
                };
                return;
            }
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                try { Record(); }
                catch (Exception e) { api.Logger.Error("HANDLERORDER failed: {0}", e); }
                // HANDLER_ORDER_STOP: seconds after the game runs to stop the server (default 3; 0 keeps it running), so other
                // mods' late binding messages reach the log first (tools/Test-SuiteContracts.ps1 waits longer)
                int stop = int.TryParse(Environment.GetEnvironmentVariable("HANDLER_ORDER_STOP"), out int s) ? s : 3;
                if (stop > 0)
                    api.Event.RegisterCallback(_ => { api.Logger.Notification("HANDLERORDER stopping the server"); api.Server.ShutDown(); }, stop * 1000);
            });
        }

        void Record()
        {
            var root = new JsonObject
            {
                ["probe"] = "tests/HandlerOrderProbe 5",
                ["side"] = "server",
                // (review 1) the run this record belongs to, and the EarthMap.dll the server loaded: a checker accepts the
                // record only when both are its own
                ["runId"] = Environment.GetEnvironmentVariable("HANDLER_ORDER_RUN_ID") ?? "",
                ["earthDllSha256"] = EarthDllHash(api),
                // (second review, finding 1) the whole package the server loaded (code, assets, modinfo, worldconfig), and
                // the run's own config
                ["earthPackageSha256"] = PackageManifest(api, out int files),
                ["earthPackageFiles"] = files,
                ["earthConfigSha256"] = ConfigHash(),
                ["game"] = Vintagestory.API.Config.GameVersion.OverallVersion,
                ["worldType"] = api.WorldManager.SaveGame.WorldType,
                ["playStyle"] = api.WorldManager.SaveGame.PlayStyle,
                ["mods"] = new JsonArray(api.ModLoader.Mods.OrderBy(m => m.Info.ModID, StringComparer.Ordinal)
                    .Select(m => (JsonNode)new JsonObject { ["id"] = m.Info.ModID, ["version"] = m.Info.Version, ["file"] = Path.GetFileName(m.SourcePath) }).ToArray()),
                ["modSystems"] = ModSystems(api, EnumAppSide.Server),
                ["worldGen"] = WorldGen(),
                ["harmony"] = Harmony(),
            };
            string path = Environment.GetEnvironmentVariable("HANDLER_ORDER_OUT");
            if (string.IsNullOrEmpty(path)) path = Path.Combine(api.DataBasePath, "handler-order.json");
            if (Sessions.On)
            {
                int session = Sessions.NextServer();
                root["session"] = session;
                root["state"] = Sessions.State(api);
                path = Sessions.Numbered(path, session);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            api.Logger.Notification("HANDLERORDER written to {0}", path);
            api.Logger.Notification("HANDLERORDER run {0} earth {1} package {2}", root["runId"], root["earthDllSha256"], root["earthPackageSha256"]);
        }

        /// <summary>
        /// SHA-256 of the earth mod's manifest: one line per file, path, a tab, its SHA-256 and a newline (paths relative to the mod, with /,
        /// sorted ordinally), the same text tools/Start-HeadlessEarth.ps1 and the hub's Test-SuiteContracts.ps1 make of the
        /// candidate's mod folder or zip.
        /// </summary>
        static string PackageManifest(ICoreAPI api, out int files)
        {
            files = 0;
            try
            {
                var mod = api.ModLoader.GetMod("earth");
                if (mod == null) return "no earth mod";
                var entries = new List<(string path, string sha)>();
                using var sha = System.Security.Cryptography.SHA256.Create();
                string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
                if (Directory.Exists(mod.SourcePath))
                    foreach (string f in Directory.GetFiles(mod.SourcePath, "*", SearchOption.AllDirectories))
                        entries.Add((Path.GetRelativePath(mod.SourcePath, f).Replace('\\', '/'), Hex(sha.ComputeHash(File.ReadAllBytes(f)))));
                else
                {
                    using var zip = System.IO.Compression.ZipFile.OpenRead(mod.SourcePath);
                    foreach (var e in zip.Entries.Where(e => !e.FullName.EndsWith("/")))
                    {
                        using var st = e.Open();
                        entries.Add((e.FullName.Replace('\\', '/'), Hex(sha.ComputeHash(st))));
                    }
                }
                entries.Sort((a, b) => string.CompareOrdinal(a.path, b.path));
                files = entries.Count;
                var text = new System.Text.StringBuilder();
                foreach (var (path, h) in entries) text.Append(path).Append('\t').Append(h).Append('\n');
                return Hex(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text.ToString())));
            }
            catch (Exception e) { return "unreadable: " + e.Message; }
        }

        /// <summary>SHA-256 of the run's ModConfig/earth.json (the test config the runner wrote), or "none".</summary>
        string ConfigHash()
        {
            try
            {
                string f = Path.Combine(api.DataBasePath, "ModConfig", "earth.json");
                if (!File.Exists(f)) return "none";
                using var sha = System.Security.Cryptography.SHA256.Create();
                return Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(f))).ToLowerInvariant();
            }
            catch (Exception e) { return "unreadable: " + e.Message; }
        }

        /// <summary>SHA-256 of the EarthMap.dll in the Earth mod this side loaded (its folder or its zip), or what is wrong.</summary>
        static string EarthDllHash(ICoreAPI api)
        {
            try
            {
                var mod = api.ModLoader.GetMod("earth");
                if (mod == null) return "no earth mod";
                string source = mod.SourcePath;
                using var sha = System.Security.Cryptography.SHA256.Create();
                if (Directory.Exists(source)) return Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(Path.Combine(source, "EarthMap.dll")))).ToLowerInvariant();
                using var zip = System.IO.Compression.ZipFile.OpenRead(source);
                var entry = zip.GetEntry("EarthMap.dll");
                if (entry == null) return "no EarthMap.dll in " + Path.GetFileName(source);
                using var s = entry.Open();
                return Convert.ToHexString(sha.ComputeHash(s)).ToLowerInvariant();
            }
            catch (Exception e) { return "unreadable: " + e.Message; }
        }

        /// <summary>The loaded systems of one side in the loader's order (by execute order), with their mod.</summary>
        static JsonArray ModSystems(ICoreAPI api, EnumAppSide side)
        {
            var list = new JsonArray();
            foreach (var system in api.ModLoader.Systems)
            {
                if (!system.ShouldLoad(side)) continue;
                list.Add(new JsonObject
                {
                    ["order"] = system.ExecuteOrder(),
                    ["type"] = system.GetType().FullName,
                    ["mod"] = system.Mod?.Info?.ModID,
                });
            }
            return list;
        }

        JsonObject WorldGen()
        {
            var types = new JsonObject();
            foreach (string worldType in new[] { "standard", "superflat" })
            {
                var handlers = api.Event.GetRegisteredWorldGenHandlers(worldType);
                if (handlers == null) continue;
                var passes = new JsonObject();
                for (int pass = 0; pass < handlers.OnChunkColumnGen.Length; pass++)
                {
                    var list = handlers.OnChunkColumnGen[pass];
                    if (list == null) continue;
                    passes[((EnumWorldGenPass)pass).ToString()] = Handlers(list);
                }
                types[worldType] = new JsonObject
                {
                    ["mapRegion"] = Handlers(handlers.OnMapRegionGen),
                    ["mapChunk"] = Handlers(handlers.OnMapChunkGen),
                    ["chunkColumn"] = passes,
                    ["init"] = InitHandlers(handlers),
                };
            }
            return types;
        }

        static JsonArray Handlers(IList list)
        {
            var array = new JsonArray();
            if (list == null) return array;
            int i = 0;
            foreach (Delegate d in list) array.Add(Describe(d, i++, 0));
            return array;
        }

        /// <summary>InitWorldGenerator's handlers: a field of the server's handler object (WorldGenHandler.OnInitWorldGen in
        /// 1.22.7), not on the public interface.</summary>
        static JsonArray InitHandlers(IWorldGenHandler handlers)
        {
            var field = FindField(handlers.GetType(), "OnInitWorldGen");
            if (!(field?.GetValue(handlers) is IList list)) return new JsonArray("not found on " + handlers.GetType().FullName);
            return Handlers(list);
        }

        static FieldInfo FindField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>A delegate as "Namespace.Type.Method" with its assembly, and, for a closure, the delegates it holds (what a
        /// wrapper wraps; Earth's Guard and ReplaceHandler both wrap).</summary>
        static JsonObject Describe(Delegate d, int index, int depth)
        {
            var o = new JsonObject
            {
                ["index"] = index,
                ["method"] = d.Method.DeclaringType?.FullName + "." + d.Method.Name,
                ["assembly"] = d.Method.DeclaringType?.Assembly.GetName().Name,
                ["target"] = d.Target?.GetType().FullName,
            };
            if (d.Target != null && depth < 4)
            {
                var inner = new JsonArray();
                foreach (var f in d.Target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    if (!typeof(Delegate).IsAssignableFrom(f.FieldType) || !(f.GetValue(d.Target) is Delegate held)) continue;
                    // only closures and wrappers: a mod system's own delegate fields are not what this handler runs
                    if (!d.Target.GetType().Name.Contains("<>") && !d.Target.GetType().Name.Contains("DisplayClass")) continue;
                    var h = Describe(held, 0, depth + 1);
                    h.Remove("index");
                    h["field"] = f.Name;
                    inner.Add(h);
                }
                foreach (var f in d.Target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal))
                    if (f.FieldType == typeof(string) && d.Target.GetType().Name.Contains("DisplayClass") && f.GetValue(d.Target) is string s)
                        o["label"] = s;
                if (inner.Count > 0) o["wraps"] = inner;
            }
            return o;
        }

        /// <summary>Every patched method in the process with its patches, sorted so the file compares line by line. Internal:
        /// tests/HandlerOrderProbeTests compiles this file and reads the JSON it gives for real patches.</summary>
        internal static JsonArray Harmony()
        {
            var rows = new List<(string key, JsonObject row)>();
            foreach (var original in HarmonyLib.Harmony.GetAllPatchedMethods())
            {
                var info = HarmonyLib.Harmony.GetPatchInfo(original);
                if (info == null) continue;
                string target = original.DeclaringType?.FullName + "." + original.Name
                    + "(" + string.Join(", ", original.GetParameters().Select(p => p.ParameterType.Name)) + ")";
                var row = new JsonObject
                {
                    ["target"] = target,
                    ["assembly"] = original.DeclaringType?.Assembly.GetName().Name,
                };
                void Add(string kind, IEnumerable<Patch> patches)
                {
                    var list = new JsonArray();
                    foreach (var p in patches.OrderBy(p => p.index))
                        list.Add(new JsonObject
                        {
                            ["owner"] = p.owner,
                            ["priority"] = p.priority,
                            ["index"] = p.index,
                            ["before"] = new JsonArray((p.before ?? new string[0]).Select(s => (JsonNode)s).ToArray()),
                            ["after"] = new JsonArray((p.after ?? new string[0]).Select(s => (JsonNode)s).ToArray()),
                            ["method"] = p.PatchMethod.DeclaringType?.FullName + "." + p.PatchMethod.Name,
                        });
                    if (list.Count > 0) row[kind] = list;
                }
                // the order Harmony runs them in: its own sort (priority, before and after, then index)
                void RunOrder(string kind, IEnumerable<Patch> patches)
                {
                    var all = patches.ToArray();
                    if (all.Length == 0) return;
                    // each patch keeps its own owner, also where two owners registered the same method (PatchRunOrder);
                    // if Harmony's sorter cannot be read, the record says so instead of giving an order
                    try { row[kind + "RunOrder"] = new JsonArray(PatchRunOrder.Labels(original, all).Select(l => (JsonNode)l).ToArray()); }
                    catch (Exception e) { row[kind + "RunOrderError"] = (e is TargetInvocationException t ? t.InnerException ?? e : e).Message; }
                }
                Add("prefixes", info.Prefixes);
                Add("postfixes", info.Postfixes);
                Add("transpilers", info.Transpilers);
                Add("finalizers", info.Finalizers);
                RunOrder("prefixes", info.Prefixes);
                RunOrder("postfixes", info.Postfixes);
                RunOrder("transpilers", info.Transpilers);
                RunOrder("finalizers", info.Finalizers);
                rows.Add((target, row));
            }
            return new JsonArray(rows.OrderBy(r => r.key, StringComparer.Ordinal).Select(r => (JsonNode)r.row).ToArray());
        }
    }
}
