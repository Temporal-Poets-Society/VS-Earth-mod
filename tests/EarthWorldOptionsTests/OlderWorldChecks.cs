using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthMap;
using Newtonsoft.Json;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

/// <summary>
/// (1.23 port P3e, design 3.6, EA-0250) An Earth world made before game 1.23: told once what 1.23 changes in it, on the game's own
/// SaveGame (VintagestoryLib) written and read back as its save file does; and the "swappedSeed" the game's seed migration puts
/// into such a world's configuration (ServerSystemLoadAndSaveGame, 1.23.0-pre.5) changes nothing Earth reads there.
/// </summary>
static class OlderWorldChecks
{
    const string SwappedSeed = "swappedSeed";

    public static void Run(string root, Action<bool, string> check)
    {
        var options = JsonConvert.DeserializeObject<ModWorldConfiguration>(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
        // an Earth world's configuration: the options' defaults, the 1:100 style's values over them
        TreeAttribute Configuration(bool migrated)
        {
            var wc = new TreeAttribute();
            foreach (var a in options.WorldConfigAttributes) if (a.Code != null && a.Default != null) wc.SetString(a.Code, a.Default);
            foreach (var kv in options.PlayStyles.First(p => p.Code == "earth").WorldConfig.Token.Children<Newtonsoft.Json.Linq.JProperty>()) wc.SetString(kv.Name, kv.Value.ToString());
            if (migrated) wc.SetBool(SwappedSeed, true);
            return wc;
        }

        // the notice: a saved world of each game, opened on this one
        ISaveGame Saved(string createdOn)
        {
            var save = new SaveGame { CreatedGameVersion = createdOn, LastSavedGameVersion = createdOn, PlayStyle = "earth", WorldType = "standard", WorldConfiguration = Configuration(true) };
            save.StoreData(EarthParams.SaveKey, new byte[] { 1 });
            return Reopened(save);
        }
        foreach (string game in new[] { "1.22.7", "1.22.0-rc.10", "1.21.6" })
        {
            var save = Saved(game);
            string told = EarthWorldOptions.OlderGameNotice(save);
            check(told != null && told.Contains("made on game " + game + ".") && told.Contains("new chunks may not match") && told.Contains("weather patterns, calendar and clouds start afresh") && told.Contains("start a new world"),
                $"EA-0250: a world of game {game} is told what 1.23 changes ({told ?? "nothing"})");
            check(EarthWorldOptions.OlderGameNotice(Reopened(save)) == told, "EA-0250: a start no admin joined leaves it for the next one");
            EarthWorldOptions.OlderGameTold(save);
            check(EarthWorldOptions.OlderGameNotice(save) == null && EarthWorldOptions.OlderGameNotice(Reopened(save)) == null, "EA-0250: once told, not again, also after the save is read back");
        }
        foreach (string game in new[] { "1.23.0-dev.1", "1.23.0-pre.3", "1.23.0-pre.4", "1.23.0-pre.5", "1.23.0-rc.1", "1.23.0", "1.23.4", "1.24.0-pre.1" })
        {
            var save = Saved(game);
            check(EarthWorldOptions.OlderGameNotice(save) == null, $"EA-0250: a world of game {game} is told nothing");
            EarthWorldOptions.OlderGameTold(save);
            check(save.GetData(EarthParams.OlderGameToldKey) == null, $"EA-0250: and nothing is stored in a world of game {game}");
        }

        // swappedSeed: no Earth setting, no text to rewrite, no param of a world
        var plain = Configuration(false);
        var swapped = Configuration(true);
        check(swapped.HasAttribute(SwappedSeed) && !plain.HasAttribute(SwappedSeed), "EA-0250: the migrated configuration carries the game's key");
        var changed = EarthWorldOptions.ChangedEarthChoices(swapped, options.WorldConfigAttributes);
        check(changed.Count > 0 && changed.SequenceEqual(EarthWorldOptions.ChangedEarthChoices(plain, options.WorldConfigAttributes)), "EA-0250: the changed Earth settings are the same with swappedSeed (" + string.Join(", ", changed) + ")");
        check(EarthWorldOptions.MakeMenuReadable(swapped, out var kept).Count == 0 && kept.Count == 0 && swapped.GetBool(SwappedSeed), "EA-0250: the start's menu repair leaves swappedSeed alone");
        static byte[] Bytes(EarthParams p) { using var s = new MemoryStream(); Serializer.Serialize(s, p); return s.ToArray(); }
        check(Bytes(ParamsBuilderChecks.NewParams(plain, new EarthMapConfig())).AsSpan().SequenceEqual(Bytes(ParamsBuilderChecks.NewParams(swapped, new EarthMapConfig()))),
            "EA-0250: params built from the configuration are the same bytes with swappedSeed");
        Console.WriteLine($"EA-0250: worlds made before game 1.23 told once; swappedSeed ignored ({changed.Count} changed Earth settings either way)");
    }

    /// <summary>The save as its file gives it back (the configuration is kept in bytes of its own, written by the server).</summary>
    internal static ISaveGame Reopened(ISaveGame save)
    {
        using var s = new MemoryStream();
        Serializer.Serialize(s, (SaveGame)save);
        s.Position = 0;
        var read = Serializer.Deserialize<SaveGame>(s);
        read.WorldConfiguration = save.WorldConfiguration;
        return read;
    }
}
