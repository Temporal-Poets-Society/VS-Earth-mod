using System;
using System.IO;
using System.Linq;
using EarthMap;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

/// <summary>
/// (EA-0248) Copied settings that make a vanilla world: the game's New world screen makes the world with the play style
/// selected in its list, even after an Earth play style was chosen or Earth's settings were pasted under Customize (coming
/// back from Customize, GuiScreenSingleplayerNewWorld.InitGui selects the list's style again and keeps the values). Such a
/// world stays vanilla (decision 0036), and is told why: each of the five Earth play styles' settings, under a vanilla style,
/// are found changed; a vanilla style's own world (every Earth option at its default, as the menu fills them in) is not.
/// The world configurations are typed as the server makes them (SaveGame.SetNewWorldConfig: each option by its data type).
/// </summary>
static class VanillaStyleNoticeChecks
{
    public static void Run(string root, Action<bool, string> check)
    {
        var json = JObject.Parse(File.ReadAllText(Path.Combine(root, "worldconfig.json")));
        var declared = JsonConvert.DeserializeObject<ModWorldConfiguration>(json.ToString());
        var attributes = declared.WorldConfigAttributes;
        check(attributes.Length > 30, "EA-0248: Earth's world options read from worldconfig.json");

        TreeAttribute World(JObject values)
        {
            var wc = new TreeAttribute();
            foreach (var a in attributes)
            {
                string value = values?[a.Code] is JValue v ? Convert.ToString(v.Value, System.Globalization.CultureInfo.InvariantCulture) : a.Default;
                switch (a.DataType)
                {
                    case EnumDataType.Bool: wc.SetBool(a.Code, bool.TryParse(value, out bool b) && b); break;
                    case EnumDataType.IntRange: case EnumDataType.IntInput: wc.SetInt(a.Code, int.Parse(value)); break;
                    case EnumDataType.DoubleRange: case EnumDataType.DoubleInput: wc.SetDouble(a.Code, double.Parse(value, System.Globalization.CultureInfo.InvariantCulture)); break;
                    default: wc.SetString(a.Code, value); break;
                }
            }
            return wc;
        }

        // a vanilla play style's world: every Earth option at its default
        var vanilla = World(null);
        check(EarthWorldOptions.ChangedEarthChoices(vanilla, attributes).Count == 0, "EA-0248: a vanilla style's world with Earth's defaults is not told anything");
        check(EarthWorldOptions.VanillaStyleNotice("surviveandbuild", EarthWorldOptions.ChangedEarthChoices(vanilla, attributes)) == null,
            "EA-0248: no notice without changed Earth settings");

        // each Earth play style's settings, made under the list's "surviveandbuild"
        foreach (var style in json["playStyles"]!.Cast<JObject>())
        {
            string code = (string)style["code"];
            var wc = World((JObject)style["worldConfig"]);
            var changed = EarthWorldOptions.ChangedEarthChoices(wc, attributes);
            string notice = EarthWorldOptions.VanillaStyleNotice("surviveandbuild", changed);
            check(changed.Count > 0 && notice != null && notice.Contains("'surviveandbuild'") && notice.Contains("select an Earth play style in the list first"),
                $"EA-0248: the {code} play style's settings under 'surviveandbuild' are told why the world stays vanilla (changed: {string.Join(", ", changed)})");
            Console.WriteLine($"EA-0248 {code} under surviveandbuild: changed {string.Join(", ", changed)}");
        }

        // values the game stores in other kinds than worldconfig.json's text (True, 500.0) count as the same
        var kinds = World(null);
        kinds.SetString("earthCanals", "False");
        kinds.SetDouble("earthRiverWidthFit", 100.0);
        check(EarthWorldOptions.ChangedEarthChoices(kinds, attributes).Count == 0, "EA-0248: a default written in another kind is still the default");

        // a world configuration without Earth's options (made outside the menu) is not told anything; neither are other mods' keys
        var bare = new TreeAttribute();
        bare.SetString("worldClimate", "realistic");
        bare.SetString("otherModSetting", "on");
        check(EarthWorldOptions.ChangedEarthChoices(bare, attributes).Count == 0, "EA-0248: no Earth options in the world, nothing to tell");
        check(EarthWorldOptions.ChangedEarthChoices(null, attributes).Count == 0 && EarthWorldOptions.ChangedEarthChoices(vanilla, null).Count == 0,
            "EA-0248: no world configuration or no declared options, nothing to tell");
    }
}
