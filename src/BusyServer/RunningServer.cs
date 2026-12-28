using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace EarthMap
{
    /// <summary>What the guards of src/BusyServer ask of the running server. One server runs in a process at a time, so this is
    /// static, as Harmony's patches are.</summary>
    internal static class RunningServer
    {
        static Func<bool> suspended;
        static Action<Action> onMainThread;
        static object chunkThread;
        static AccessTools.FieldRef<object, bool> toWrite;

        internal static void Is(Func<bool> suspended, Action<Action> onMainThread, object chunkThread = null)
        {
            RunningServer.suspended = suspended;
            RunningServer.onMainThread = onMainThread;
            RunningServer.chunkThread = chunkThread;
        }

        /// <param name="flag">ChunkServerThread.runOffThreadSaveNow, or null.</param>
        internal static void SaveFlag(FieldInfo flag) => toWrite = flag == null ? null : AccessTools.FieldRefAccess<object, bool>(flag);

        /// <summary>A save, a backup or a singleplayer's menu asks every thread of the server to pause.</summary>
        internal static bool PauseAsked => suspended?.Invoke() == true;

        /// <summary>A save has paused the server and let it go on, and the chunk thread has still to write its chunks.</summary>
        internal static bool SaveToWrite
        {
            get
            {
                if (toWrite == null || chunkThread == null) return false;
                // the game sets the flag before it ends the pause: whoever saw the pause end sees the flag, on ARM processors too
                Interlocked.MemoryBarrier();
                return toWrite(chunkThread);
            }
        }

        internal static void OnMainThread(Action task)
        {
            if (task != null) onMainThread?.Invoke(task);
        }
    }
}
