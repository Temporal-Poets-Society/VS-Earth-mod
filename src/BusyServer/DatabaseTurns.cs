using System.Threading;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>Rule 1 of src/BusyServer: the save's methods that skip its lock take it, so none runs inside another thread's
    /// transaction.</summary>
    internal static class DatabaseTurns
    {
        internal static void Enter(SQLiteDBConnection __instance, ref bool __state) => Monitor.Enter(__instance.transactionLock, ref __state);

        /// <summary>(a finalizer: it also runs when the method throws)</summary>
        internal static void Leave(SQLiteDBConnection __instance, bool __state)
        {
            if (__state) Monitor.Exit(__instance.transactionLock);
        }
    }
}
