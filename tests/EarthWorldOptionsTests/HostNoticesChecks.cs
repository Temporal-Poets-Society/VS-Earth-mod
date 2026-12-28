using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

/// <summary>
/// (EA-0248, EA-0250) HostNotices as EarthMapSystem runs it, on the game's own SaveGame, each server session a new one on the
/// save as its file gives it back: who is told what, how often, and what the save keeps until then. That EarthMapSystem calls
/// it is CompositionTests' (HostNoticeWiring).
/// </summary>
static class HostNoticesChecks
{
    public static void Run(Action<bool, string> check)
    {
        static bool Box(string text) => text.Contains("\"Make an Earth world\" was ticked") && text.Contains("'surviveandbuild'");
        static bool Older(string text) => text.Contains("made on game 1.22.7.");
        static int Entries(ISaveGame save) => ((SaveGame)save).ModData.Count;
        (HostNotices Notices, TestLog Log) Start(ISaveGame save, params string[] session)
        {
            var (logger, log) = TestLog.Create();
            var notices = new HostNotices(save, logger);
            foreach (string notice in session) notices.Add(notice);
            notices.AddSaved();
            return (notices, log);
        }

        // (EA-0140) a warning of this session: logged, told the first who can act on it; without one, nothing
        {
            var (logger, log) = TestLog.Create();
            var notices = new HostNotices(World("1.23.0-pre.5", false), logger);
            notices.Warn(null);
            notices.Warn("both make the weather");
            var admin = PlayerStub.Create("admin", true);
            notices.NowPlaying(admin.Player);
            check(log.Lines.Count == 1 && log.Lines[0].Text.Contains("both make") && admin.Stub.Messages.SequenceEqual(new[] { "both make the weather" }), "host notices: a session's warning is logged and told once");
        }

        foreach (var (name, made, box, says) in new (string, string, bool, System.Func<string, bool>)[] { ("the box's", "1.23.0-pre.5", true, Box), ("the older world's", "1.22.7", false, Older) })
        {
            // a session nobody who can act on it joins, then the server restarts
            var save = World(made, box);
            int entries = Entries(save);
            var (first, log) = Start(save);
            var guest = PlayerStub.Create("guest", false);
            first.NowPlaying(guest.Player);
            check(log.Lines.Count == 1 && says(log.Lines[0].Text), $"host notices: {name} notice is logged at the start");
            check(guest.Stub.Messages.Count == 0 && Entries(save) == entries, $"host notices: a player without controlserver is not told {name} notice, and nothing is marked");

            save = OlderWorldChecks.Reopened(save);
            var (second, again) = Start(save);
            check(again.Lines.Count == 1 && says(again.Lines[0].Text), $"host notices: {name} notice is logged again after a restart nobody was told before");
            var admin = PlayerStub.Create("admin", true);
            second.NowPlaying(guest.Player);
            second.NowPlaying(admin.Player);
            check(admin.Stub.Messages.Count == 1 && says(admin.Stub.Messages[0]) && guest.Stub.Messages.Count == 0, $"host notices: the first admin to join after a restart is told {name} notice");
            second.NowPlaying(admin.Player);
            check(admin.Stub.Messages.Count == 1, $"host notices: an admin who rejoins the session is not told {name} notice again");
            var back = PlayerStub.Create("admin", true);
            second.NowPlaying(back.Player);
            check(back.Stub.Messages.Count == 0, $"host notices: nor on the player object of a new connection ({name})");
            var other = PlayerStub.Create("other", true);
            second.NowPlaying(other.Player);
            check(other.Stub.Messages.Count == 1 && says(other.Stub.Messages[0]), $"host notices: a second admin is told {name} notice in the same session");

            save = OlderWorldChecks.Reopened(save);
            var (third, silent) = Start(save);
            var later = PlayerStub.Create("admin", true);
            third.NowPlaying(later.Player);
            check(silent.Lines.Count == 0 && later.Stub.Messages.Count == 0, $"host notices: the session after {name} notice was told is silent");
        }

        // both and the spawn's, which the session that made the world adds
        {
            var save = World("1.22.7", true);
            var (notices, log) = Start(save, "the spawn's", null);
            var admin = PlayerStub.Create("admin", true);
            var other = PlayerStub.Create("other", true);
            foreach (var p in new[] { admin, admin, other }) notices.NowPlaying(p.Player);
            foreach (var p in new[] { admin, other })
                check(p.Stub.Messages.Count == 3 && p.Stub.Messages[0] == "the spawn's" && Box(p.Stub.Messages[1]) && Older(p.Stub.Messages[2]), "host notices: the spawn's, the box's and the older world's are each told once to each admin");
            check(log.Lines.Count == 2, "host notices: the spawn's is its caller's to log");
            check(Start(OlderWorldChecks.Reopened(save)).Log.Lines.Count == 0, "host notices: all told, the next session is silent");
        }

        // worlds with nothing to keep: silent, and nothing new in the save
        {
            var save = World("1.23.0-pre.5", false);
            int entries = Entries(save);
            var (notices, log) = Start(save);
            var admin = PlayerStub.Create("admin", true);
            notices.NowPlaying(admin.Player);
            check(log.Lines.Count == 0 && admin.Stub.Messages.Count == 0 && Entries(save) == entries, "host notices: an Earth world without the keys is told nothing and stores nothing");

            var (plain, _) = Start(save, "a vanilla world's");
            plain.NowPlaying(admin.Player);
            EarthWorldOptions.BoxTold(save);
            check(admin.Stub.Messages.SequenceEqual(new[] { "a vanilla world's" }) && Entries(save) == entries, "host notices: a notice of the session alone stores nothing");

            var left = World("1.23.0-pre.5", true);
            EarthWorldOptions.BoxTold(left);
            check(Start(OlderWorldChecks.Reopened(left)).Log.Lines.Count == 0, "host notices: a box world left vanilla after all has nothing more to tell");
        }
        Console.WriteLine("  host notices: told once a session to each admin, kept in the save until the first");
    }

    /// <summary>A saved Earth world, its style from the box or its own.</summary>
    static ISaveGame World(string made, bool box)
    {
        var wc = new TreeAttribute();
        wc.SetBool(WorldOptions.EarthWorldKey, true);
        var save = new SaveGame { CreatedGameVersion = made, LastSavedGameVersion = made, PlayStyle = box ? "surviveandbuild" : "earth", WorldType = "standard", WorldConfiguration = wc, IsNewWorld = true };
        if (box) EarthWorldOptions.AdoptEarthStyle(save, true);
        save.StoreData(EarthParams.SaveKey, new byte[] { 1 });
        return OlderWorldChecks.Reopened(save);
    }
}

/// <summary>A player on the server: the chat lines it got.</summary>
public class PlayerStub : DispatchProxy
{
    string uid;
    bool admin;
    public readonly List<string> Messages = new();

    public static (IServerPlayer Player, PlayerStub Stub) Create(string uid, bool admin)
    {
        var player = DispatchProxy.Create<IServerPlayer, PlayerStub>();
        var stub = (PlayerStub)(object)player;
        (stub.uid, stub.admin) = (uid, admin);
        return (player, stub);
    }

    protected override object Invoke(MethodInfo method, object[] args)
    {
        switch (method.Name)
        {
            case "get_PlayerUID": return uid;
            case "HasPrivilege": return admin || (string)args[0] != Privilege.controlserver;
            case "SendMessage" when (int)args[0] == GlobalConstants.CurrentChatGroup: Messages.Add((string)args[1]); return null;
            default: throw new NotSupportedException(method.Name);
        }
    }
}
