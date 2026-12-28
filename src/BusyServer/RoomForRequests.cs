using System;
using HarmonyLib;

namespace EarthMap
{
    /// <summary>Rule 6 of src/BusyServer: a queue long enough for many players apart.</summary>
    internal static class RoomForRequests
    {
        /// <summary>Columns: a view of 256 blocks is 289, so about 70 players apart. 30 and 60 bots ran with it where the game's 2,000 stopped
        /// the server at 30 (SU-0009). An empty place costs 8 bytes. The game rounds
        /// it up to 32,768.</summary>
        internal const int Columns = 20000;

        /// <summary>(the stages of world generation, which size the queue's index locks: the game's most)</summary>
        const int Stages = 7;

        /// <summary>Exchanges the chunk thread's queue while it is still empty, before the world's first column. The line for the log, or
        /// null when the owner's own setting has room enough.</summary>
        internal static string Make(object chunkThread)
        {
            var field = AccessTools.Field(chunkThread.GetType(), "requestedChunkColumns");
            object queue = field?.GetValue(chunkThread);
            if (queue == null || AccessTools.Property(queue.GetType(), "Capacity")?.GetValue(queue) is not int has
                || AccessTools.Property(queue.GetType(), "Count")?.GetValue(queue) is not int waiting
                || AccessTools.Constructor(queue.GetType(), new[] { typeof(int), typeof(int) }) == null)
                return "Earth could not make the server's queue of columns longer: this game version keeps it otherwise. Set RequestChunkColumnsQueueSize to " + Columns + " in servermagicnumbers.json.";
            if (has >= Columns || waiting > 0) return null;
            queue = Activator.CreateInstance(queue.GetType(), Columns, Stages);
            field.SetValue(chunkThread, queue);
            return "Earth: room for " + AccessTools.Property(queue.GetType(), "Capacity").GetValue(queue) + " columns in the server's queue in place of " + has + ", for players far apart (servermagicnumbers.json, RequestChunkColumnsQueueSize, can set more).";
        }
    }
}
