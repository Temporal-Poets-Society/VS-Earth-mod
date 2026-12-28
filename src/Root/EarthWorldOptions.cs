using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// The Earth tab's choices applied to the running game: the height and size into the save and the map, the strings the
    /// game's Edit screen can read, and the notice for a new world of another play style. What the options are and how they
    /// read is <see cref="WorldOptions"/>.
    /// </summary>
    public static class EarthWorldOptions
    {
        /// <summary>
        /// For a new world: the Earth tab's height into the save and the server's map. Runs in StartPre, before any mod reads
        /// the height (vanilla's sea level at AssetsFinalize); the game builds the map from the save again after the start
        /// phase. Returns a line for the log, or null when the World generation tab's height stays.
        /// </summary>
        public static string ApplyHeight(ICoreServerAPI sapi)
        {
            var save = sapi.WorldManager.SaveGame;
            int height = WorldOptions.Height(save.WorldConfiguration, out string bad), was = sapi.WorldManager.MapSizeY;
            if (bad != null)
                return string.Format("Earth height '{0}' is not {1} to {2} in steps of 32; this world keeps the World generation tab's {3}.", bad, WorldOptions.MinHeight, WorldOptions.MaxHeight, was);
            if (height == 0 || height == was) return null;
            var field = save.GetType().GetField("MapSizeY", BindingFlags.Public | BindingFlags.Instance);
            object map = sapi.World.GetType().GetField("WorldMap", BindingFlags.Public | BindingFlags.Instance)?.GetValue(sapi.World);
            var init = map?.GetType().GetMethod("Init", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int), typeof(int), typeof(int) }, null);
            if (field == null || field.FieldType != typeof(int) || init == null)
                throw new MissingMemberException(save.GetType().FullName, "MapSizeY / WorldMap.Init");
            field.SetValue(save, height);
            init.Invoke(map, new object[] { sapi.WorldManager.MapSizeX, height, sapi.WorldManager.MapSizeZ });
            return string.Format("Earth height: world height {0} from the Earth tab (the World generation tab's was {1}).", height, was);
        }

        /// <summary>
        /// (EA-0247) The world list's Edit button (the game's Modify world screen, WorldConfig.loadFromSavegame) reads a save's
        /// world configuration by writing it out as JSON without escaping its strings (TreeAttribute.ToJsonToken) and parsing
        /// that: one " or \ in a string crashes the game there. Earth's Start coordinates invite both: the degrees, minutes and
        /// seconds Google Maps gives (56°56'58.6"N 24°06'18.7"E) are one of the forms its description names. The menu runs no
        /// mod code, so at every server start Earth rewrites the strings of its own keys (the "earth" prefix) that hold one of
        /// the two: " as ″ (Core.Coordinates reads both as seconds), \ as /. Only where Earth reads the value the same after
        /// (<see cref="ReadsTheSame"/>): a value it would read differently is left as it is and comes back in
        /// <paramref name="kept"/> (the Edit screen still can't open that world). Nothing else is changed: other mods' and the
        /// game's keys, and every other character. Returns the keys it changed.
        /// </summary>
        public static List<string> MakeMenuReadable(ITreeAttribute wc, out List<string> kept)
        {
            var changed = new List<string>();
            kept = new List<string>();
            if (wc == null) return changed;
            foreach (var entry in wc)
            {
                if (!entry.Key.StartsWith("earth", StringComparison.Ordinal) || entry.Value is not StringAttribute s || s.value == null) continue;
                string now = MenuReadable(s.value);
                if (now == s.value) continue;
                (ReadsTheSame(entry.Key, s.value, now) ? changed : kept).Add(entry.Key);
            }
            foreach (string key in changed) wc.SetString(key, MenuReadable(wc.GetString(key)));
            return changed;
        }

        /// <summary>
        /// Whether Earth reads <paramref name="after"/> as it reads <paramref name="before"/> for this key: the Start
        /// coordinates through Core.Coordinates (both unreadable, or both the same latitude and longitude to the bit); any other
        /// setting by its number, as Earth's number settings read it (both no number, or the same one to the bit). A setting
        /// read as a word (a dropdown's value) can't change its reading: no value Earth accepts holds ", \, ″ or /, so such a
        /// value is unrecognised before and after and takes the setting's fallback both times.
        /// </summary>
        public static bool ReadsTheSame(string key, string before, string after)
        {
            if (key == WorldOptions.SpawnCoordinatesKey)
            {
                bool a = Coordinates.TryParse(before, out double la, out double loa, out _), b = Coordinates.TryParse(after, out double lb, out double lob, out _);
                return a == b && (!a || BitConverter.DoubleToInt64Bits(la) == BitConverter.DoubleToInt64Bits(lb)
                    && BitConverter.DoubleToInt64Bits(loa) == BitConverter.DoubleToInt64Bits(lob));
            }
            bool na = WorldOptions.TryPercent(before, out double xa), nb = WorldOptions.TryPercent(after, out double xb);
            return na == nb && (!na || BitConverter.DoubleToInt64Bits(xa) == BitConverter.DoubleToInt64Bits(xb));
        }

        /// <summary>
        /// (EA-0248) The Earth-tab settings of a new world that differ from their defaults (<paramref name="attributes"/>: the
        /// options Earth declares, worldconfig.json). The game's New world screen makes a world with the play style selected in
        /// its list, even when an Earth play style was chosen under Customize or Earth's settings were pasted there: coming back
        /// from Customize selects the list's style again and keeps the values (GuiScreenSingleplayerNewWorld.InitGui, 1.22.7).
        /// Such a world is not an Earth world (decision 0036: settings are never evidence of the play style, the menu fills in
        /// every option's default), so a new world of another style with changed Earth settings is told why it stays vanilla
        /// (<see cref="VanillaStyleNotice"/>). Every Earth play style turns the box on, and all but 1:100's, whose other settings are the defaults, change the size too.
        /// </summary>
        public static List<string> ChangedEarthChoices(ITreeAttribute wc, IEnumerable<WorldConfigurationAttribute> attributes)
        {
            var changed = new List<string>();
            if (wc == null || attributes == null) return changed;
            foreach (var a in attributes)
            {
                if (a?.Code == null || !a.OnCustomizeScreen || !a.Code.StartsWith("earth", StringComparison.Ordinal) || !wc.HasAttribute(a.Code)) continue;
                if (!SameSetting(WorldOptions.Get(wc, a.Code, ""), a.Default ?? "")) changed.Add(a.Code);
            }
            return changed;
        }

        static bool SameSetting(string a, string b)
        {
            a = a.Trim(); b = b.Trim();
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            return double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y) && x == y;
        }

        /// <summary>(EA-0248) What a new world of <paramref name="playStyle"/> with changed Earth settings is told, in the log and
        /// in chat to whoever can act on it; null when no Earth setting was changed.</summary>
        public static string VanillaStyleNotice(string playStyle, IReadOnlyCollection<string> changed)
        {
            if (changed == null || changed.Count == 0) return null;
            return string.Format("Earth: this new world was made with the play style '{0}', not an Earth play style, so it keeps vanilla " +
                "generation, although its Earth settings were changed ({1}). The game's New world screen makes the world with the play " +
                "style selected in its list, even when an Earth play style was chosen or Earth's settings were pasted under Customize: " +
                "for an Earth world, select an Earth play style in the list first, then Customize, or turn on Make an Earth world on the Earth tab.",
                string.IsNullOrEmpty(playStyle) ? "(none)" : playStyle, string.Join(", ", changed));
        }

        /// <summary>(EA-0417) What a new world is told whose old settings ask for the real distribution of ores on vanilla's rock, where
        /// it has none; null for every other world. Rocks and ores can't ask for it. WorldParamsBuilder has said it in the log.</summary>
        public static string RealOresNotice(ITreeAttribute wc, bool regionalRock)
        {
            if (regionalRock || !WorldOptions.RealOresChosen(wc)) return null;
            return "Earth: this world's settings ask for the real distribution of ores (earthOreDeposits \"real\") on vanilla rock (earthRocks). " +
                "That works only with regional rock or ground columns, so this world has the game's ores. For real ores, make a new world and choose " +
                "ores at real places under Rocks and ores on the tab Earth: land and water. In a server's world configuration that is earthRocksAndOres " +
                "\"regional-real\" or \"groundcolumns-real\".";
        }

        /// <summary>
        /// (EA-0248) A new world made with the Earth tab's "Make an Earth world" on under another play style (the list's, which
        /// the New world screen keeps whatever was chosen or pasted under Customize) takes the Earth play style of its Earth size
        /// (<see cref="WorldOptions.EarthStyleFor"/>), with the world list's name for it. Before anything reads the play style;
        /// a world with saved params, an existing world and an Earth style's world are left as they are. The style it had stays in
        /// the save until the host is told (<see cref="BoxNotice"/>). A line for the log, or null.
        /// </summary>
        public static string AdoptEarthStyle(ISaveGame save, bool enabled)
        {
            if (save.GetData(EarthParams.SaveKey) != null) return null;
            string style = WorldOptions.EarthStyleFor(WorldOptions.IsNewWorld(save), save.WorldType, save.PlayStyle, save.WorldConfiguration, enabled);
            if (style == null) return null;
            string was = save.PlayStyle;
            save.PlayStyle = style;
            // (SaveGame.PlayStyleLangCode, not on ISaveGame: the name the world list and server list show)
            var langCode = save.GetType().GetField("PlayStyleLangCode", BindingFlags.Public | BindingFlags.Instance);
            if (langCode?.FieldType == typeof(string)) langCode.SetValue(save, "preset-" + style);
            if (string.IsNullOrEmpty(was)) was = "(none)";
            save.StoreData(EarthParams.BoxStyleKey, Encoding.UTF8.GetBytes(was));
            return string.Format("Earth: \"Make an Earth world\" is on, so this new world of the play style '{0}' is made as an Earth world, play style '{1}'.", was, style);
        }

        /// <summary>
        /// (EA-0248) What a world the box made an Earth world (<see cref="AdoptEarthStyle"/>) is told, in the log and in chat to
        /// whoever can act on it; null for every other world and once it was told (<see cref="BoxTold"/>). The box can be a leftover: the New
        /// world screen keeps the values of an Earth play style customized before when another style is then selected in its
        /// list, and no mod code runs there before a launch's first world (<see cref="ListSelectPrefix"/> clears it after that).
        /// </summary>
        public static string BoxNotice(ISaveGame save)
        {
            if (save.GetData(EarthParams.BoxStyleKey) is not { Length: > 0 } was) return null;
            return string.Format("Earth: this world was made with the play style '{0}', but it is an Earth world (play style '{1}') because " +
                "\"Make an Earth world\" was ticked on the Earth tab under Customize (earthWorld in a server's world configuration). For a vanilla " +
                "world, make a new world with that box unticked.", Encoding.UTF8.GetString(was), save.PlayStyle);
        }

        /// <summary>The box's notice has reached the chat, or the world stays vanilla after all: nothing left to tell.</summary>
        public static void BoxTold(ISaveGame save)
        {
            if (BoxNotice(save) != null) save.StoreData(EarthParams.BoxStyleKey, Array.Empty<byte>());
        }

        /// <summary>The first build of game 1.23, whose world generation and seeds this Earth is made for. The game swaps the seeds
        /// of a world made before it at its first load (ServerSystemLoadAndSaveGame, the configuration's "swappedSeed"): the world
        /// generation seed takes the old value and the other one, which vanilla's
        /// weather, calendar and clouds and Earth's weather (decision 0130) read, a new one.</summary>
        const string FirstGame = "1.23.0-dev.1";

        /// <summary>(1.23 port, the author's decision A, EA-0250) What an Earth world made before game 1.23 is told, in the log and
        /// in chat to whoever can act on it; null for a world of this game and once it was told (<see cref="OlderGameTold"/>).</summary>
        public static string OlderGameNotice(ISaveGame save)
        {
            string made = save.CreatedGameVersion;
            if (save.GetData(EarthParams.OlderGameToldKey) is { Length: > 0 } || !GameVersion.IsLowerVersionThan(made, FirstGame)) return null;
            return string.Format("Earth: this world was made on game {0}. On 1.23 its new chunks may not match the ones already there, and the weather " +
                "patterns, calendar and clouds start afresh. For a clean Earth, start a new world.", made);
        }

        /// <summary>The notice has reached the chat: kept in the save, so that it is given once.</summary>
        public static void OlderGameTold(ISaveGame save)
        {
            if (OlderGameNotice(save) != null) save.StoreData(EarthParams.OlderGameToldKey, new byte[] { 1 });
        }

        /// <summary>The game's WorldConfig, which holds the New world screen's choices: the selected play style's code, the play
        /// styles in the list's order, and the values set under Customize (bound by PatchVanilla's NewWorldBoxTable).</summary>
        internal static FieldInfo ScreenStyle, ScreenStyles, ScreenCustomValues;

        /// <summary>
        /// (EA-0248) Before the New world screen's list selects a play style (GuiScreenSingleplayerNewWorld.OnClickCellLeft, which
        /// then fills the screen from that style and the values kept from Customize): a change to a style that is not Earth's
        /// clears "Make an Earth world", which an Earth style customized before has left there. Only here: coming back from
        /// Customize (a style picked in its dropdown, settings pasted there) does not pass the list, and a click on the style
        /// already selected changes nothing, so a box the player turned on there stays.
        /// </summary>
        internal static void ListSelectPrefix(int cellIndex, object ___wcu)
        {
            if (ScreenStyles?.GetValue(___wcu) is not List<PlayStyle> styles || cellIndex < 0 || cellIndex >= styles.Count) return;
            string style = styles[cellIndex].Code;
            if (WorldOptions.IsEarthStyle(style) || style == ScreenStyle?.GetValue(___wcu) as string) return;
            (ScreenCustomValues?.GetValue(___wcu) as Dictionary<string, WorldConfigurationValue>)?.Remove(WorldOptions.EarthWorldKey);
        }

        /// <summary>A string as <see cref="MakeMenuReadable"/> stores it.</summary>
        public static string MenuReadable(string value) => value?.Replace('"', '″').Replace('\\', '/');

        /// <summary>
        /// For a new world: writes the size option into the world's worldWidth / worldLength and the save's map size. The
        /// game reads worldWidth / worldLength into the save before mods start and builds the map from the save after their
        /// start phase, so this runs in StartServerSide. Returns a line for the log.
        /// </summary>
        public static string ApplySize(ICoreServerAPI sapi)
        {
            var save = sapi.WorldManager.SaveGame;
            var wc = save.WorldConfiguration;
            string value = WorldOptions.Get(wc, WorldOptions.SizeKey, SpawnSearch.DefaultScale.ToString(CultureInfo.InvariantCulture)).Trim();
            if (value.Equals(WorldOptions.VanillaSize, StringComparison.OrdinalIgnoreCase))
                return string.Format("Earth size: the World generation tab's {0} × {1}.", WorldOptions.Get(wc, "worldWidth", "?"), WorldOptions.Get(wc, "worldLength", "?"));
            SpawnSearch.SizeFor(value, out int width, out int length, out bool bad);
            var t = save.GetType();
            var fx = t.GetField("MapSizeX", BindingFlags.Public | BindingFlags.Instance);
            var fz = t.GetField("MapSizeZ", BindingFlags.Public | BindingFlags.Instance);
            if (fx == null || fz == null || fx.FieldType != typeof(int) || fz.FieldType != typeof(int))
                throw new MissingFieldException(t.FullName, "MapSizeX/MapSizeZ");
            fx.SetValue(save, width);
            fz.SetValue(save, length);
            wc.SetString("worldWidth", width.ToString(CultureInfo.InvariantCulture));
            wc.SetString("worldLength", length.ToString(CultureInfo.InvariantCulture));
            return (bad ? string.Format("Earth size '{0}' is not a scale; using 1:{1}. ", value, SpawnSearch.DefaultScale) : "") +
                string.Format(CultureInfo.InvariantCulture, "Earth size: 1:{0:0.#}, world {1} × {2} blocks (Cylinder World's ring {3}, {4} blocks of seam ocean beyond each side).",
                    SpawnSearch.ScaleOf(length), width, length, 2 * length, SpawnSearch.SeamMargin);
        }
    }
}
