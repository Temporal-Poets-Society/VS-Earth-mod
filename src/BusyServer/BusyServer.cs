using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>Starts and ends the guards for busy servers (src/BusyServer/README.md).</summary>
    internal static class BusyServer
    {
        const string HarmonyId = "earth.busyserver";

        static Harmony harmony;

        /// <param name="bind">Binds PatchVanilla.BusyServerTable.</param>
        internal static void Start(ICoreServerAPI api, Action<Harmony> bind, ILogger log)
        {
            Stop();
            object server = api.World;
            object chunkThread = AccessTools.Field(server.GetType(), "chunkThread")?.GetValue(server);
            var asked = AccessTools.PropertyGetter(server.GetType(), "Suspended");
            if (chunkThread == null || asked == null)
            {
                log.Warning("Earth: the guards for busy servers are off: this game version has no ServerMain.{0}.", chunkThread == null ? "chunkThread" : "Suspended");
                return;
            }
            RunningServer.Is(AccessTools.MethodDelegate<Func<bool>>(asked, server), task => api.Event.EnqueueMainThreadTask(task, "earth-loaded"), chunkThread);
            object moreThreads = AccessTools.Field(chunkThread.GetType(), "additionalWorldGenThreadsCount")?.GetValue(chunkThread);
            // (SU-0020; decision 0140 measured it)
            if (moreThreads is int more and > 0)
                log.Warning("Earth: this server makes land on {0} threads (MaxWorldgenThreads in servermagicnumbers.json). That is not safe: with 6 a test server stopped after 38 seconds, and a save's land may be written late. Set it to 1, the game's own number.", more + 1);
            LoadTurns.Begin(moreThreads is 0);
            harmony = new Harmony(HarmonyId);
            try { bind(harmony); }
            catch { Stop(); throw; }
            if (api.Server.IsDedicated && RoomForRequests.Make(chunkThread) is string line) log.Notification("{0}", line);
        }

        internal static void Stop()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            RunningServer.Is(null, null);
            LoadTurns.Begin(false);
        }
    }
}
