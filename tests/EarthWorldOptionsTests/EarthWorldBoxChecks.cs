using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using EarthMap;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.Common;

/// <summary>
/// (EA-0248, 1.23 port P4) "Make an Earth world": the New world screen makes the world with the play style selected in its
/// list, even after an Earth play style was chosen under Customize or an Earth world's settings were pasted there. Driven
/// through the game's own WorldConfig (VintagestoryLib, the screen's steps from GuiScreenSingleplayerNewWorld and
/// GuiScreenWorldCustomize, the server's from SaveGame.SetNewWorldConfig) with survival's and Earth's world options: the
/// world still comes out as Survive and Build, now with the box on, and Earth takes it as an Earth world of its size. A plain
/// Survive and Build world, a world with the box turned off and an existing world keep their style; an Earth style's
/// world is Earth as before. The box of an Earth style customized before goes when another style is then selected in the list
/// (EarthWorldOptions.ListSelectPrefix; PatchVanillaTests binds it to the screen), and a world the box made Earth is told so.
/// </summary>
static class EarthWorldBoxChecks
{
    public static void Run(string root, string game, Action<bool, string> check)
    {
        // the rule on its own
        var on = new TreeAttribute();
        on.SetBool(WorldOptions.EarthWorldKey, true);
        on.SetString(WorldOptions.SizeKey, "100");
        check(WorldOptions.EarthStyleFor(true, "standard", "surviveandbuild", on, true) == "earth", "EA-0248: the box makes a Survive and Build world the 1:100 Earth style");
        foreach (var (size, style) in new[] { ("200", "earth-200"), ("50", "earth-50"), ("25", "earth-25"), ("10", "earth-10"), ("5", "earth"), ("vanilla", "earth"), ("", "earth") })
        {
            on.SetString(WorldOptions.SizeKey, size);
            check(WorldOptions.EarthStyleFor(true, "standard", "wildernesssurvival", on, true) == style, $"EA-0248: Earth size '{size}' takes the play style {style}");
        }
        on.SetString(WorldOptions.SizeKey, "100");
        check(WorldOptions.EarthStyleFor(false, "standard", "surviveandbuild", on, true) == null, "EA-0248: an existing world never changes its style");
        check(WorldOptions.EarthStyleFor(true, "superflat", "creativebuilding", on, true) == null, "EA-0248: a superflat world stays as it is");
        check(WorldOptions.EarthStyleFor(true, "standard", "surviveandbuild", on, false) == null, "EA-0248: earth.json's kill switch still keeps worlds vanilla");
        check(WorldOptions.EarthStyleFor(true, "standard", "earth-50", on, true) == null, "EA-0248: an Earth style keeps its own");
        var off = new TreeAttribute();
        off.SetBool(WorldOptions.EarthWorldKey, false);
        check(WorldOptions.EarthStyleFor(true, "standard", "surviveandbuild", off, true) == null && WorldOptions.EarthStyleFor(true, "standard", "surviveandbuild", new TreeAttribute(), true) == null,
            "EA-0248: box off or missing: the world keeps its style");
        var text = new TreeAttribute();
        text.SetString(WorldOptions.EarthWorldKey, "True");
        check(WorldOptions.EarthStyleFor(true, "standard", "surviveandbuild", text, true) == "earth", "EA-0248: the box as text (a server's world configuration) counts");

        // the game's world creation screen
        var survivalJson = SurvivalWorldConfig(game);
        check(survivalJson != null, "EA-0248: survival's world options read from " + Path.Combine(game, "Mods", "VSSurvivalMod.dll"));
        var mods = new List<ModContainer>
        {
            Container(JsonConvert.DeserializeObject<ModWorldConfiguration>(survivalJson)),
            Container(JsonConvert.DeserializeObject<ModWorldConfiguration>(File.ReadAllText(Path.Combine(root, "worldconfig.json")))),
        };
        var list = new WorldConfig(mods) { IsNewWorld = true };
        int survive = list.PlayStyles.FindIndex(p => p.Code == "surviveandbuild"), earth = list.PlayStyles.FindIndex(p => p.Code == "earth");
        check(survive >= 0 && earth >= 0 && list.PlayStyles.Where(p => WorldOptions.IsEarthStyle(p.Code)).All(p => p.WorldConfig[WorldOptions.EarthWorldKey].AsBool(false)),
            "EA-0248: the list holds Survive and Build and the Earth styles, each Earth style with the box on");

        // an Earth world's settings, as the Modify screen's copy button puts them on the clipboard
        string Copied(string style) { var w = new WorldConfig(mods) { IsNewWorld = true }; w.selectPlayStyle(style); return w.ToJson(); }

        // the members PatchVanilla's NewWorldBoxTable binds
        FieldInfo Member(string name) => typeof(WorldConfig).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        (EarthWorldOptions.ScreenStyle, EarthWorldOptions.ScreenStyles, EarthWorldOptions.ScreenCustomValues) = (Member("playstylecode"), Member("playstyles"), Member("worldConfigsCustom"));

        // clicks: the styles then clicked in the list, with Earth's hook on the click (hooked) or as before a launch's first world
        (string Style, TreeAttribute Config) Create(int listIndex, Action<WorldConfig> customize, bool hooked = true, params int[] clicks)
        {
            var screen = new WorldConfig(mods) { IsNewWorld = true };
            screen.selectPlayStyle(listIndex);
            if (customize != null)
            {
                var c = screen.Clone();
                customize(c);
                screen = c;                         // OnReturnFromCustomizer(didApply: true)
                screen.selectPlayStyle(listIndex);  // InitGui: the list's style again, the Customize values kept
            }
            foreach (int click in clicks)           // OnClickCellLeft
            {
                if (hooked) EarthWorldOptions.ListSelectPrefix(click, screen);
                screen.selectPlayStyle(click);
            }
            string style = screen.CurrentPlayStyle.Code;
            // the server: SaveGame.SetNewWorldConfig
            var server = new WorldConfig(mods);
            server.selectPlayStyle(style);
            var values = new Dictionary<string, WorldConfigurationValue>();
            server.loadWorldConfigValues(screen.Jworldconfig, values);
            server.updateJWorldConfigFrom(values);
            return (style, server.Jworldconfig.ToAttribute() as TreeAttribute);
        }
        // Apply under Customize: every option takes the value shown (GuiScreenWorldCustomize.ApplyConfigs)
        void Apply(WorldConfig c) => c.loadWorldConfigValues(c.Jworldconfig, c.WorldConfigsCustom);

        var dropdown = Create(survive, c => { c.selectPlayStyle("earth-10"); Apply(c); });
        var pasted = Create(survive, c => { c.FromJson(Copied("earth-50")); });
        var pastedOff = Create(survive, c => { c.FromJson(Copied("earth-50")); c.WorldConfigsCustom[WorldOptions.EarthWorldKey].Value = false; c.updateJWorldConfig(); });
        var defaultsOff = Create(survive, c => { c.FromJson(Copied("earth")); c.WorldConfigsCustom[WorldOptions.EarthWorldKey].Value = false; c.updateJWorldConfig(); });
        var plain = Create(survive, null);
        var listEarth = Create(earth, null);

        check(dropdown.Style == "surviveandbuild" && WorldOptions.EarthStyleFor(true, "standard", dropdown.Style, dropdown.Config, true) == "earth-10",
            $"EA-0248: an Earth style picked under Customize: the game makes '{dropdown.Style}', the box makes it Earth at its size (earth-10)");
        check(pasted.Style == "surviveandbuild" && WorldOptions.EarthStyleFor(true, "standard", pasted.Style, pasted.Config, true) == "earth-50",
            $"EA-0248: an Earth world's settings pasted under Customize: the game makes '{pasted.Style}', the box makes it Earth at its size (earth-50)");
        check(pastedOff.Style == "surviveandbuild" && WorldOptions.EarthStyleFor(true, "standard", pastedOff.Style, pastedOff.Config, true) == null
            && EarthWorldOptions.VanillaStyleNotice(pastedOff.Style, EarthWorldOptions.ChangedEarthChoices(pastedOff.Config, mods[1].WorldConfig.WorldConfigAttributes)) is string notice
            && notice.Contains("Make an Earth world"),
            "EA-0248: pasted settings with the box turned off stay vanilla, and the notice names the box");
        check(WorldOptions.EarthStyleFor(true, "standard", defaultsOff.Style, defaultsOff.Config, true) == null && EarthWorldOptions.ChangedEarthChoices(defaultsOff.Config, mods[1].WorldConfig.WorldConfigAttributes).Count == 0,
            "SU-0025: 1:100's settings are the defaults, so with the box turned off nothing of Earth's is changed and nothing is told");
        check(plain.Style == "surviveandbuild" && !WorldOptions.EarthWorldBox(plain.Config) && WorldOptions.EarthStyleFor(true, "standard", plain.Style, plain.Config, true) == null
            && !WorldOptions.CreatesEarth(true, "standard", plain.Style, true),
            "EA-0248: a plain Survive and Build world keeps its style and stays vanilla");
        check(listEarth.Style == "earth" && WorldOptions.EarthWorldBox(listEarth.Config) && WorldOptions.EarthStyleFor(true, "standard", listEarth.Style, listEarth.Config, true) == null
            && WorldOptions.CreatesEarth(true, "standard", listEarth.Style, true),
            "EA-0248: an Earth style selected in the list is an Earth world as before, its style kept");

        // (the P4 review's P2-1) the list: an Earth style customized, then another style selected
        static string Takes((string Style, TreeAttribute Config) w) => WorldOptions.EarthStyleFor(true, "standard", w.Style, w.Config, true);
        int wilderness = list.PlayStyles.FindIndex(p => p.Code == "wildernesssurvival");
        var left = Create(earth, Apply, clicks: survive);
        check(left.Style == "surviveandbuild" && Takes(left) == null && !WorldOptions.EarthWorldBox(left.Config),
            $"EA-0248: list Earth, Apply, list Survive and Build is a vanilla world (it would be '{Takes(left) ?? "vanilla"}')");
        // (1:100's other settings are the defaults: another size shows what stays)
        var leftFifty = Create(list.PlayStyles.FindIndex(p => p.Code == "earth-50"), Apply, clicks: survive);
        check(!WorldOptions.EarthWorldBox(leftFifty.Config) && EarthWorldOptions.ChangedEarthChoices(leftFifty.Config, mods[1].WorldConfig.WorldConfigAttributes).Count > 0, "EA-0248: the other values set under Customize stay as the game keeps them");
        var unhooked = Create(earth, Apply, hooked: false, survive);
        check(Takes(unhooked) == "earth", "EA-0248: without the hook (a launch's first world) the box carries over, so that world needs its notice");
        check(Takes(Create(survive, c => { c.FromJson(Copied("earth-50")); }, clicks: survive)) == "earth-50", "EA-0248: a click on the style already selected keeps a pasted box");
        check(wilderness >= 0 && Takes(Create(survive, c => { c.FromJson(Copied("earth-50")); }, clicks: wilderness)) == null, "EA-0248: selecting yet another style clears a pasted box");
        var back = Create(earth, Apply, clicks: new[] { survive, earth });
        check(back.Style == "earth" && WorldOptions.EarthWorldBox(back.Config), "EA-0248: back to the Earth style, its box is on again");
        // a second world in the same launch: the screen is a new one (PatchVanillaTests checks that the game drops the old)
        check(Takes(Create(survive, null)) == null, "EA-0248: a second world on a new screen starts with the box off");

        // the notice: exactly when the box makes the world Earth under another style, and once
        string Told((string Style, TreeAttribute Config) w, string worldType = "standard", bool isNew = true, bool enabled = true)
        {
            var (save, fake) = SaveStub.Create(w.Style, worldType, isNew, w.Config);
            string line = EarthWorldOptions.AdoptEarthStyle(save, enabled);
            string told = EarthWorldOptions.BoxNotice(save);
            check((line != null) == (told != null) && (told != null) == (fake.PlayStyle != w.Style), $"EA-0248: the notice goes with the change of style ('{w.Style}' -> '{fake.PlayStyle}')");
            EarthWorldOptions.BoxTold(save);
            check(EarthWorldOptions.BoxNotice(save) == null, "EA-0248: the box's notice is given once");
            return told;
        }
        check(Told(unhooked) is string leftover && leftover.Contains("'surviveandbuild'") && leftover.Contains("'earth'") && leftover.Contains("\"Make an Earth world\" was ticked") && leftover.Contains("For a vanilla world"),
            "EA-0248: a leftover box's world is told why it is an Earth world and how to make a vanilla one");
        check(Told(dropdown) != null && Told(pasted) != null, "EA-0248: so is a world of a style picked in the dropdown or pasted");
        check(Told(listEarth) == null && Told(plain) == null && Told(pastedOff) == null && Told(left) == null, "EA-0248: an Earth style's world and a vanilla world are told nothing about the box");
        check(Told(dropdown, isNew: false) == null && Told(dropdown, worldType: "superflat") == null && Told(dropdown, enabled: false) == null, "EA-0248: nor is a world Earth does not make");
        // a first start that stopped after the save was written: the next one finds the Earth style, and still tells
        var (stopped, _) = SaveStub.Create(dropdown.Style, "standard", true, dropdown.Config);
        EarthWorldOptions.AdoptEarthStyle(stopped, true);
        check(EarthWorldOptions.AdoptEarthStyle(stopped, true) == null && EarthWorldOptions.BoxNotice(stopped)?.Contains("'surviveandbuild'") == true,
            "EA-0248: a creation finished at its second start is told then");

        Console.WriteLine($"EA-0248 on the game's WorldConfig: dropdown {dropdown.Style} -> earth-10, pasted {pasted.Style} -> earth-50, plain {plain.Style}, list {listEarth.Style}");
    }

    static ModContainer Container(ModWorldConfiguration config)
    {
        var mod = (ModContainer)RuntimeHelpers.GetUninitializedObject(typeof(ModContainer));
        mod.Status = ModStatus.Enabled;
        typeof(Mod).GetProperty(nameof(Mod.WorldConfig))!.SetValue(mod, config);
        return mod;
    }

    /// <summary>Survival's world options: VSSurvivalMod.dll's ModInfo attribute, as the game's mod loader reads them.</summary>
    static string SurvivalWorldConfig(string game)
    {
        string dll = Path.Combine(game, "Mods", "VSSurvivalMod.dll");
        if (!File.Exists(dll)) return null;
        var data = Assembly.LoadFrom(dll).GetCustomAttributesData().FirstOrDefault(a => a.AttributeType == typeof(ModInfoAttribute));
        var named = data?.NamedArguments.FirstOrDefault(a => a.MemberName == nameof(ModInfoAttribute.WorldConfig));
        return named?.TypedValue.Value as string;
    }
}

/// <summary>A savegame: its play style, world type and configuration, and the data mods store in it.</summary>
public class SaveStub : DispatchProxy
{
    public string PlayStyle, WorldType;
    public bool IsNew;
    public ITreeAttribute Config;
    public readonly Dictionary<string, byte[]> Data = new();

    public static (ISaveGame Save, SaveStub Stub) Create(string playStyle, string worldType, bool isNew, ITreeAttribute config)
    {
        var save = DispatchProxy.Create<ISaveGame, SaveStub>();
        var stub = (SaveStub)(object)save;
        (stub.PlayStyle, stub.WorldType, stub.IsNew, stub.Config) = (playStyle, worldType, isNew, config);
        return (save, stub);
    }

    protected override object Invoke(MethodInfo method, object[] args)
    {
        switch (method.Name)
        {
            case "get_PlayStyle": return PlayStyle;
            case "set_PlayStyle": PlayStyle = (string)args[0]; return null;
            case "get_WorldType": return WorldType;
            case "get_IsNew": return IsNew;
            case "get_WorldConfiguration": return Config;
            case "GetData" when !method.IsGenericMethod: return Data.GetValueOrDefault((string)args[0]);
            case "StoreData" when !method.IsGenericMethod: Data[(string)args[0]] = (byte[])args[1]; return null;
            default: throw new NotSupportedException(method.Name);
        }
    }
}
