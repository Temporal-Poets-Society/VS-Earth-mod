using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Load = System.Collections.Generic.KeyValuePair<Vintagestory.API.MathTools.HorRectanglei, Vintagestory.API.Server.ChunkLoadOptions>;

namespace EarthMap
{
    /// <summary>
    /// Rules 3 and 4 of src/BusyServer: the land players wait for is made one load at a time, each with only the columns it
    /// needs, and a load gives way to a pause and to a save's writing. All of it runs on the chunk thread, in this order: <see cref="NothingToLoad"/>
    /// and <see cref="TakeNext"/> choose the load, <see cref="BeginLoad"/> to <see cref="EndLoad"/> surround it,
    /// <see cref="BeforeLook"/> and <see cref="BeforeStep"/> decide what it does next, and <see cref="NothingToLoad"/> then settles it.
    /// </summary>
    internal static class LoadTurns
    {
        /// <summary>The game's step in which a column is finished (EnumWorldGenPass.Done).</summary>
        const int Finished = (int)EnumWorldGenPass.Done;
        /// <summary>A step takes up to some tenths of a second; a second without one means the load waits on a column outside its rings.</summary>
        const int PatienceMs = 1000;
        /// <summary>A queue emptied under a load that often is too short for it: then the game's own way, and its message.</summary>
        const int MostRestarts = 3;
        /// <summary>The game leaves the save's step out of a round that comes within two milliseconds of the last, and one round can last long.</summary>
        const int SaveRounds = 10;

        internal static int CallSites;

        static bool oneThread;
        static Load? running, waiting;
        static bool loading, gaveWay, allColumns;
        static int x1, z1, x2, z2, restarts;
        static long lastStep;
        /// <summary>For how many rounds loads have waited for a save's writing, and since when.</summary>
        static int saveRounds;
        static long saveSeen;
        /// <summary>The main thread has put in place what a load that was left had already finished: else it would be made a second time.</summary>
        static volatile bool caughtUp;

        /// <param name="oneThread">The server makes land on one thread; with several, a load also waits for the others' columns.</param>
        internal static void Begin(bool oneThread)
        {
            LoadTurns.oneThread = oneThread;
            running = waiting = null;
            loading = gaveWay = false;
            restarts = 0;
            saveRounds = 0;
        }

        /// <summary>In place of "the queue is empty" in the chunk thread's round: also after one load, when a pause is asked for, and while a save is to be written.</summary>
        internal static bool NothingToLoad(ConcurrentQueue<Load> queue)
        {
            if (running is { } load)
            {
                running = null;
                if (gaveWay)
                {
                    waiting = load;
                    caughtUp = false;
                    RunningServer.OnMainThread(() => caughtUp = true);
                }
                else { restarts = 0; RunningServer.OnMainThread(load.Value.OnLoaded); }
                return true;
            }
            return SaveGoesFirst() || RunningServer.PauseAsked || (waiting == null ? queue.IsEmpty : !caughtUp);
        }

        /// <summary>The chunk thread writes a save's chunks in the step after this one, so a load begun now holds them up for as long as it
        /// lasts, a minute and more; without it they are written in this same round. The game takes its flag back once they are.
        /// A flag that is not taken back holds each load for a second (and ten rounds), not for good.</summary>
        static bool SaveGoesFirst()
        {
            if (!RunningServer.SaveToWrite) { saveRounds = 0; return false; }
            if (saveRounds++ == 0) saveSeen = Environment.TickCount64;
            if (saveRounds <= SaveRounds || Environment.TickCount64 - saveSeen <= PatienceMs) return true;
            saveRounds = 0;
            return false;
        }

        /// <summary>In place of taking the queue's first: the load that gave way before the others. The game is not given the load's
        /// "it is loaded", as that comes only when the load was not left (<see cref="NothingToLoad"/>).</summary>
        internal static bool TakeNext(ConcurrentQueue<Load> queue, out Load next)
        {
            next = default;
            if (waiting is { } first) waiting = null;
            else if (!queue.TryDequeue(out first)) return false;
            running = first;
            next = new Load(first.Key, new ChunkLoadOptions { ChunkGenParams = first.Value.ChunkGenParams });
            return true;
        }

        internal static void BeginLoad(int chunkX1, int chunkZ1, int chunkX2, int chunkZ2, bool isStartupLoad)
        {
            loading = !isStartupLoad;
            gaveWay = false;
            allColumns = !oneThread;
            (x1, z1, x2, z2) = (chunkX1, chunkZ1, chunkX2, chunkZ2);
            lastStep = Environment.TickCount64;
        }

        /// <summary>(a finalizer: it also runs when the load throws, which is then not loaded)</summary>
        internal static void EndLoad(Exception __exception)
        {
            loading = false;
            if (__exception != null) running = null;
        }

        /// <summary>Before each look at the queue (CleanupRequestsQueue): with several generation threads the load may have no step of
        /// its own for a while, and must see the pause here.</summary>
        internal static void BeforeLook(ref int ___blockingRequestsRemaining) => GivesWay(ref ___blockingRequestsRemaining);

        /// <summary>Whether the load is left, for a pause or an emptied queue. Without requests left to wait for, the game ends it.</summary>
        static bool GivesWay(ref int blockingRequestsRemaining)
        {
            if (!loading || (!gaveWay && !RunningServer.PauseAsked)) return false;
            gaveWay = true;
            blockingRequestsRemaining = 0;
            return true;
        }

        /// <summary>Before a column's next step: false leaves it where it is.</summary>
        internal static bool BeforeStep(IChunkColumnGenerateRequest chunkRequest, int stage, ref int ___blockingRequestsRemaining, ref bool __result)
        {
            if (!loading) return true;
            if (!GivesWay(ref ___blockingRequestsRemaining))
            {
                if (allColumns || Needs(chunkRequest.ChunkX, chunkRequest.ChunkZ, stage)) return true;
                if (Environment.TickCount64 - lastStep > PatienceMs) return allColumns = true;
            }
            __result = false;
            return false;
        }

        internal static void AfterStep(bool __result)
        {
            if (loading && __result) lastStep = Environment.TickCount64;
        }

        /// <summary>Whether the load needs a column's next step: its own columns until they are finished, the ring around them up to
        /// one step before that, the next ring two, and so on. The first step, terrain, needs no neighbours.</summary>
        internal static bool Needs(int chunkX, int chunkZ, int step)
        {
            int ring = Math.Max(Math.Max(x1 - chunkX, chunkX - x2), Math.Max(z1 - chunkZ, chunkZ - z2));
            return ring <= 0 || (ring < Finished - 1 && step < Finished - ring);
        }

        /// <summary>The queue is emptied (it was full) while a load runs: its own columns are gone from it, so it begins again.</summary>
        internal static void QueueEmptied(ref int ___blockingRequestsRemaining)
        {
            if (!loading || gaveWay || restarts >= MostRestarts) return;
            restarts++;
            gaveWay = true;
            ___blockingRequestsRemaining = 0;
        }

        internal static IEnumerable<CodeInstruction> RoundTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var isEmpty = AccessTools.PropertyGetter(typeof(ConcurrentQueue<Load>), nameof(ConcurrentQueue<Load>.IsEmpty));
            var take = AccessTools.Method(typeof(ConcurrentQueue<Load>), nameof(ConcurrentQueue<Load>.TryDequeue));
            foreach (var ins in instructions)
            {
                string mine = ins.Calls(isEmpty) ? nameof(NothingToLoad) : ins.Calls(take) ? nameof(TakeNext) : null;
                if (mine == null) { yield return ins; continue; }
                CallSites++;
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(LoadTurns), mine)).MoveLabelsFrom(ins);
            }
        }
    }
}
