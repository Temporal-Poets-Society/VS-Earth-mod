using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>What a world's start has to say to whoever can act on it (a player with controlserver: the single player's host,
    /// a server's admins), in chat, once a session each. The saved ones (<see cref="AddSaved"/>) wait in the save until then, as
    /// a server may restart before an admin joins.</summary>
    internal sealed class HostNotices
    {
        readonly ISaveGame save;
        readonly ILogger log;
        readonly List<(string Text, Action<ISaveGame> Told)> pending = new();
        readonly HashSet<string> told = new();

        public HostNotices(ISaveGame save, ILogger log)
        {
            this.save = save;
            this.log = log;
        }

        /// <summary>A notice of this session only (the caller logs it), or null.</summary>
        public void Add(string notice)
        {
            if (notice != null) pending.Add((notice, null));
        }

        /// <summary>As <see cref="Add"/>, logged here as a warning.</summary>
        public void Warn(string notice)
        {
            if (notice == null) return;
            log.Warning("{0}", notice);
            Add(notice);
        }

        /// <summary>An Earth world's notices that have not reached the chat yet, each logged at every start until then: the box
        /// that made it an Earth world (EA-0248), what game 1.23 changes in an older one (EA-0250).</summary>
        public void AddSaved()
        {
            if (EarthWorldOptions.BoxNotice(save) is string box)
            {
                log.Warning("{0}", box);
                pending.Add((box, EarthWorldOptions.BoxTold));
            }
            if (EarthWorldOptions.OlderGameNotice(save) is string older)
            {
                log.Notification("{0}", older);
                pending.Add((older, EarthWorldOptions.OlderGameTold));
            }
        }

        /// <summary>The server's PlayerNowPlaying: also raised when a player comes back in the same session.</summary>
        public void NowPlaying(IServerPlayer player)
        {
            if (pending.Count == 0 || !player.HasPrivilege(Privilege.controlserver) || !told.Add(player.PlayerUID)) return;
            // (CurrentChatGroup, here and in every other line Earth writes: the tab the player has open. From 1.23.0-pre.5 on that is
            // "Nearby" at first, and a line for General would switch them there, or go unseen where that is turned off)
            foreach (var notice in pending)
            {
                player.SendMessage(GlobalConstants.CurrentChatGroup, notice.Text, EnumChatType.Notification);
                notice.Told?.Invoke(save);
            }
        }
    }
}
