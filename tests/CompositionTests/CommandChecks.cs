// (EA-0431, EA-0432; security review of 21 December 2026) Who may ask each /earth subcommand, replayed offline against the
// built DLL: EarthCommands.Register makes the command tree on a recording stand-in of the game's command API, and each
// subcommand is asked, as the game asks it (its own or its parent's privilege, then its preconditions), by a survival
// player, a creative player and an admin. A new subcommand fails here until it is put in one of the lists below.
using System.Reflection;
using EarthMap;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

static partial class Checks
{
    /// <summary>One command of the tree as EarthCommands.Register builds it: its privilege, preconditions and subcommands.</summary>
    public class CommandNode : DispatchProxy
    {
        internal string Name;
        internal CommandNode Parent;
        internal string OwnPrivilege;
        internal readonly List<CommandPreconditionDelegate> Preconditions = new();
        internal readonly Dictionary<string, CommandNode> Subs = new(StringComparer.Ordinal);
        internal bool Handled, RequiresPlayer;

        internal static CommandNode Make(string name, CommandNode parent)
        {
            var node = (CommandNode)(object)Create<IChatCommand, CommandNode>();
            node.Name = name; node.Parent = parent;
            return node;
        }

        internal string Privilege => OwnPrivilege ?? Parent?.Privilege;
        internal string Path => Parent == null ? Name : Parent.Path + " " + Name;

        protected override object Invoke(MethodInfo method, object[] args)
        {
            switch (method.Name)
            {
                case "BeginSubCommand":
                case "BeginSub":
                    var sub = Make((string)args[0], this);
                    Subs[sub.Name] = sub;
                    return sub;
                case "EndSubCommand":
                case "EndSub":
                    return Parent;
                case "RequiresPrivilege": OwnPrivilege = (string)args[0]; return this;
                case "RequiresPlayer":
                    RequiresPlayer = true;
                    Preconditions.Add(a => a.Caller.Player == null ? TextCommandResult.Error("Caller must be player") : TextCommandResult.Success());
                    return this;
                case "WithPreCondition": Preconditions.Add((CommandPreconditionDelegate)args[0]); return this;
                case "HandleWith": Handled = true; return this;
                case "get_Name": return Name;
            }
            var rt = method.ReturnType;
            if (rt == typeof(IChatCommand)) return this;
            if (rt == typeof(void)) return null;
            return rt.IsValueType ? Activator.CreateInstance(rt) : null;
        }

        internal IEnumerable<CommandNode> All()
        {
            foreach (var sub in Subs.Values)
            {
                yield return sub;
                foreach (var deeper in sub.All()) yield return deeper;
            }
        }
    }

    /// <summary>The game's command API as Register uses it: one root per name, the parsers.</summary>
    public class CommandApi : DispatchProxy
    {
        internal readonly Dictionary<string, CommandNode> Roots = new(StringComparer.Ordinal);
        internal CommandArgumentParsers Parsers;

        protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
        {
            "Create" or "Get" or "GetOrCreate" => Roots.TryGetValue((string)args[0], out var r) ? r : Roots[(string)args[0]] = CommandNode.Make((string)args[0], null),
            "get_Parsers" => Parsers,
            _ => method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null,
        };
    }

    /// <summary>What the game answers a caller who runs <paramref name="node"/>: whether the privilege lets it, and each
    /// precondition's result (EarthMap.CommandAccess, the cooldowns).</summary>
    static (bool Allowed, string Why) Ask(CommandNode node, Caller caller)
    {
        // as ChatCommandImpl.Execute: the preconditions of each command on the path, then the leaf's privilege
        var path = new List<CommandNode>();
        for (var n = node; n != null; n = n.Parent) path.Insert(0, n);
        var callArgs = new TextCommandCallingArgs { Caller = caller };
        foreach (var n in path)
            foreach (var pre in n.Preconditions)
            {
                var r = pre(callArgs);
                if (r.Status == EnumCommandStatus.Error) return (false, r.StatusMessage);
            }
        return caller.HasPrivilege(node.Privilege) ? (true, "") : (false, "no privilege " + node.Privilege);
    }

    static Caller Player(World w, string uid, EnumGameMode mode, params string[] privileges)
    {
        var player = Fake.Make<IServerPlayer>("player " + uid, w.Log, w.Show);
        var data = Fake.Make<IWorldPlayerData>("player " + uid + ".WorldData", w.Log, w.Show);
        ((Fake)(object)data).Values["get_CurrentGameMode"] = mode;
        ((Fake)(object)player).Values["get_WorldData"] = data;
        ((Fake)(object)player).Values["get_PlayerUID"] = uid;
        ((Fake)(object)player).Values["HasPrivilege"] = false;   // what it may do is CallerPrivileges'
        return Caller.FromPlayer(player, 0, privileges);
    }

    internal static void CommandAccessChecks()
    {
        var w = new World();
        var api = Fake.Make<ICoreServerAPI>("api", w.Log, w.Show);
        var commands = (CommandApi)(object)DispatchProxy.Create<IChatCommandApi, CommandApi>();
        commands.Parsers = new CommandArgumentParsers(api);
        ((Fake)(object)api).Values["get_ChatCommands"] = commands;
        var system = new EarthMapSystem();
        var root = (EarthRoot)typeof(EarthMapSystem).GetField("root", Any).GetValue(system);
        new EarthCommands(system, root, api, Fake.Make<ILogger>("log", w.Log, w.Show)).Register(api);
        Check(commands.Roots.TryGetValue("earth", out var earth), "EarthCommands.Register makes /earth");

        // what each subcommand shows decides who may ask it (src/Host/README.md, "Who may ask what")
        string[] open = { "info", "forest", "site", "elevation" };
        string[] hidden = { "ores", "geology", "water", "volcano", "where", "trees", "fauna", "plants", "placement",
            "propick", "orelayers", "woods", "census" };
        string[] admin = { "siterules", "cost", "snowlight", "relight", "map", "story",
            "checkrivers", "elevation download", "elevation cancel", "boattest" };
        var other = new Dictionary<string, string> { ["tp"] = Privilege.tp, ["date"] = Privilege.time };
        var listed = open.Concat(hidden).Concat(admin).Concat(other.Keys).Select(n => "earth " + n).ToHashSet(StringComparer.Ordinal);
        var made = earth.All().ToDictionary(n => n.Path, StringComparer.Ordinal);
        foreach (var path in made.Keys.Where(p => !listed.Contains(p)))
            Check(false, $"/{path} is in no list of CommandChecks.cs: decide who may ask it (src/Host/README.md) and list it");
        foreach (var path in listed.Where(p => !made.ContainsKey(p)))
            Check(false, $"/{path} is listed but not made");

        int n = 0;
        foreach (var (name, i) in open.Concat(hidden).Concat(admin).Select((x, i) => (x, i)))
        {
            var node = made["earth " + name];
            // a fresh player each time: the cooldowns count per player
            var survival = Player(w, "s" + i, EnumGameMode.Survival, Privilege.chat);
            var creative = Player(w, "c" + i, EnumGameMode.Creative, Privilege.chat);
            var boss = Player(w, "a" + i, EnumGameMode.Survival, Privilege.chat, Privilege.controlserver);
            var console = Caller.FromConsole();
            var (s, sWhy) = Ask(node, survival);
            var (c, cWhy) = Ask(node, creative);
            var (a, aWhy) = Ask(node, boss);
            var (k, kWhy) = Ask(node, console);
            bool isOpen = open.Contains(name), isHidden = hidden.Contains(name);
            Check(s == isOpen, $"/earth {name}: a survival player {(isOpen ? "may" : "may not")} ask it ({(s ? "allowed" : sWhy)})");
            Check(c == (isOpen || isHidden), $"/earth {name}: a creative player without controlserver {(isOpen || isHidden ? "may" : "may not")} ask it ({(c ? "allowed" : cWhy)})");
            Check(a, $"/earth {name}: an admin may ask it ({aWhy})");
            Check(k == !node.RequiresPlayer, $"/earth {name}: the console {(node.RequiresPlayer ? "is refused, as it has no position" : "may ask it")} ({(k ? "allowed" : kWhy)})");
            n++;
        }
        foreach (var (name, privilege) in other)
            Check(made["earth " + name].Privilege == privilege, $"/earth {name} needs {privilege} (has {made["earth " + name].Privilege})");

        // the costly ones: once in a while per player, not for everyone at once
        foreach (string name in new[] { "site", "volcano" })
        {
            var node = made["earth " + name];
            var one = Player(w, "again-" + name, EnumGameMode.Creative, Privilege.chat);
            var two = Player(w, "other-" + name, EnumGameMode.Creative, Privilege.chat);
            bool first = Ask(node, one).Allowed, second = Ask(node, one).Allowed, otherPlayer = Ask(node, two).Allowed;
            Check(first && !second, $"/earth {name}: a player who just ran it waits before the next run (first {first}, second {second})");
            Check(otherPlayer, $"/earth {name}: another player is not held up by the first one's wait");
        }
        long now = 0;
        var cooldown = new CommandCooldown(TimeSpan.FromSeconds(5), () => now);
        var p = new TextCommandCallingArgs { Caller = Player(w, "clock", EnumGameMode.Survival, Privilege.chat) };
        bool atStart = cooldown.Precondition(p).Status != EnumCommandStatus.Error;
        now = 4999;
        bool tooSoon = cooldown.Precondition(p).Status == EnumCommandStatus.Error;
        now = 5000;
        bool afterGap = cooldown.Precondition(p).Status != EnumCommandStatus.Error;
        Check(atStart && tooSoon && afterGap, $"CommandCooldown: a run, refused 4.999 s later, allowed 5 s later ({atStart}, {tooSoon}, {afterGap})");
        Console.WriteLine($"  /earth access: {n} subcommands asked as survival, creative, admin and console; cooldowns on site and volcano");
    }
}
