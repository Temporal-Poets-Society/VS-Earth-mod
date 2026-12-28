using System;
using System.Collections.Generic;
using System.Globalization;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// (EA-0431, EA-0432; security review of 21 December 2026) Who may ask the <c>/earth</c> commands that show what a survival
    /// player finds only by prospecting and digging, and how often a command that costs the server real work may run.
    /// Both are game preconditions (<see cref="IChatCommand.WithPreCondition"/>): the game asks them before the command's
    /// arguments are read, and an error stops it there.
    /// </summary>
    static class CommandAccess
    {
        /// <summary>
        /// Only an admin or a player in creative mode (the author, 21 December 2026, on <c>/earth ores</c>: "admin and
        /// creative"): the caller has the server-control privilege (the console and command blocks do), or plays in creative
        /// mode, where every block is to be had anyway. For the commands that show hidden places: real ore deposits and their
        /// coordinates, the blocks under the player's feet, the water table and the aquifer, a volcano's vent and interior.
        /// </summary>
        internal static TextCommandResult AdminOrCreative(TextCommandCallingArgs args)
        {
            var caller = args.Caller;
            if (caller != null && (caller.HasPrivilege(Privilege.controlserver) || caller.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative))
                return TextCommandResult.Success();
            return TextCommandResult.Error("Only in creative mode or with the controlserver privilege: this command shows what survival players find by " +
                "prospecting and digging.", "noprivilege");
        }
    }

    /// <summary>
    /// (EA-0432) One run per player every <see cref="Gap"/> of a command whose work is done on the server's main thread and
    /// can take long (a search out to 10 km, a volcano planned from fine heights). The console has none. Main thread only,
    /// as the game runs commands.
    /// </summary>
    sealed class CommandCooldown
    {
        /// <summary>Players remembered before the ones whose wait is over are forgotten (one entry per player who ran it).</summary>
        const int PruneAbove = 256;

        internal readonly TimeSpan Gap;
        readonly Func<long> clockMs;
        readonly Dictionary<string, long> nextAt = new(StringComparer.Ordinal);

        /// <param name="clockMs">Milliseconds of a steady clock (tests); <see cref="Environment.TickCount64"/> by default.</param>
        internal CommandCooldown(TimeSpan gap, Func<long> clockMs = null)
        {
            Gap = gap;
            this.clockMs = clockMs ?? (() => Environment.TickCount64);
        }

        /// <summary>The precondition: an error while this player's last run is less than <see cref="Gap"/> ago, else the run is
        /// counted from now.</summary>
        internal TextCommandResult Precondition(TextCommandCallingArgs args)
        {
            string who = args.Caller?.Player?.PlayerUID;
            if (who == null) return TextCommandResult.Success();
            long now = clockMs();
            if (nextAt.TryGetValue(who, out long at) && now < at)
                return TextCommandResult.Error(string.Format(CultureInfo.InvariantCulture, "Wait {0:0} s before running this again.", Math.Ceiling((at - now) / 1000.0)), "cooldown");
            if (nextAt.Count >= PruneAbove)
                foreach (var key in new List<string>(nextAt.Keys))
                    if (nextAt[key] <= now) nextAt.Remove(key);
            nextAt[who] = now + (long)Gap.TotalMilliseconds;
            return TextCommandResult.Success();
        }
    }
}
