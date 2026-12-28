using System.Threading;

namespace EarthMap
{
    /// <summary>Rule 2 of src/BusyServer: a server thread that works does not say it is paused.</summary>
    internal static class HonestPause
    {
        /// <summary>Before a thread's round: first "not paused", then a look whether a pause was asked for meanwhile. In this
        /// order one of the two sees the other: the server the withdrawn word, or the thread the pause.</summary>
        internal static bool BeforeRound(ref bool ___paused, ref bool ___ShouldPause, ref bool __result)
        {
            Volatile.Write(ref ___paused, false);
            Interlocked.MemoryBarrier();
            if (!RunningServer.PauseAsked && !Volatile.Read(ref ___ShouldPause)) return true;
            __result = false;
            return false;
        }
    }
}
