using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace EarthMap
{
    /// <summary>
    /// Earth's own rocks (gneiss, schist, quartzite, gypsum, dolostone) get their crafted stone textures the way vanilla
    /// makes its own: vanilla's shared template for each block type (cobblestone, ashlar, drystone, polished rock ...),
    /// recoloured into the Earth rock's palette (StoneRecolour). Runs in the client when assets load, before block textures
    /// are collected, and replaces the data of Earth's shipped textures of the same names; those stay as the fallback when
    /// vanilla's template is missing. Rocks whose textures come from another mod (Geology Additions, Advanced Geology) are
    /// left alone. The author, 7 November: "look how vanilla is done and try to match implementation, especially on cobble
    /// and ashlar blocks".
    /// </summary>
    public class EarthStoneTextures : ModSystem
    {
        public static readonly string[] Rocks = ReadStoneList("rock");
        const string Stone = "block/stone/";

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

        public override void AssetsLoaded(ICoreAPI api)
        {
            try { Generate((ICoreClientAPI)api); }
            catch (Exception e) { Mod.Logger.Warning("Earth stone textures: kept Earth's own drawings ({0}).", e.Message); }
        }

        void Generate(ICoreClientAPI capi)
        {
            var assets = capi.Assets;
            bool Ours(IAsset a) => StoneRecolour.OwnAssetFolder(a?.Origin?.OriginPath, Mod.SourcePath, Mod.FileName, Path.Combine(GamePaths.Cache, "unpack"));
            IAsset Get(string path) => assets.TryGet(new AssetLocation("game", "textures/" + path + ".png"));
            var bitmaps = new Dictionary<string, (int[] px, int w, int h)>();
            (int[] px, int w, int h)? Pixels(IAsset a)
            {
                if (a == null) return null;
                string key = a.Location.ToString();
                if (bitmaps.TryGetValue(key, out var hit)) return hit;
                using var bmp = a.ToBitmap(capi);
                if (bmp == null) return null;
                return bitmaps[key] = (bmp.Pixels, bmp.Width, bmp.Height);
            }
            StoneRecolour.Palette? Measure(params string[] paths)
            {
                var imgs = paths.Select(p => Pixels(Get(p))).Where(b => b != null).Select(b => b.Value.px).ToList();
                return imgs.Count == 0 ? null : StoneRecolour.Measure(imgs);
            }
            string[] RockFiles(string rock) => Enumerable.Range(1, 4).Select(i => Stone + "rock/" + rock + i).ToArray();
            var origins = new Dictionary<IAssetOrigin, RegeneratedOrigin>();

            // Decision 0077: Earth's crushed minerals and grog from vanilla's crushed template nearest in colour, moved into
            // the palette of Earth's own drawing (which stays as the fallback).
            try
            {
                string made = Crushed(assets, Pixels, origins);
                if (made != null) Mod.Logger.Notification("Earth crushed textures drawn from vanilla's crushed templates: {0}.", made);
            }
            catch (Exception e) { Mod.Logger.Warning("Earth crushed textures: kept Earth's own drawings ({0}).", e.Message); }

            // Vanilla's rocks: every rock with a cobblestone template, a rock texture and a sand, not drawn by Earth.
            var references = new Dictionary<string, StoneRecolour.Palette>(StringComparer.Ordinal);
            foreach (var a in assets.GetManyInCategory("textures", Stone + "cobblestone/", "game", false))
            {
                string name = a.Location.Path.Substring(("textures/" + Stone + "cobblestone/").Length);
                if (name.Contains('/') || !name.EndsWith("1.png", StringComparison.Ordinal)) continue;
                string rock = name.Substring(0, name.Length - "1.png".Length);
                if (Rocks.Contains(rock) || Ours(Get(Stone + "rock/" + rock + "1")) || Get(Stone + "sand/" + rock) == null) continue;
                var pal = Measure(RockFiles(rock));
                if (pal != null) references[rock] = pal.Value;
            }
            if (references.Count == 0) { Mod.Logger.Notification("Earth stone textures: no vanilla stone templates found; Earth's own drawings kept."); return; }

            var report = new List<string>();
            foreach (string code in Rocks)
            {
                if (!Ours(Get(Stone + "rock/" + code + "1"))) continue; // not Earth's rock here (absent, or another mod's)
                var ours = Measure(RockFiles(code));
                if (ours == null) continue;
                string reference = StoneRecolour.Nearest(references, ours.Value);
                var oursSand = Measure(Stone + "sand/" + code);
                var refSand = Measure(Stone + "sand/" + reference);
                var oursGravel = Measure(Stone + "gravel/" + code);
                var refGravel = Measure(Stone + "gravel/" + reference);
                var refStones = Measure(Enumerable.Range(1, 4).Select(i => Stone + StoneRecolour.GravelStones + "/" + reference + i).ToArray());
                int count = 0;
                foreach (string dir in StoneRecolour.TemplateDirs)
                {
                    bool gravel = dir is StoneRecolour.Gravel or StoneRecolour.GravelStones;
                    var (from, to) = StoneRecolour.SandPalette(dir) ? (refSand, oursSand) : gravel ? (dir == StoneRecolour.Gravel ? refGravel : refStones, oursGravel) : (references[reference], ours);
                    if (from == null || to == null) continue;
                    string refPrefix = "textures/" + Stone + dir + "/" + reference;
                    var made = new List<byte[]>();
                    foreach (var a in assets.GetManyInCategory("textures", Stone + dir + "/" + reference, "game", true)
                                            .OrderBy(a => a.Location.Path, StringComparer.Ordinal))
                    {
                        string suffix = a.Location.Path.Substring(refPrefix.Length);
                        if (suffix.Contains('/') || suffix.Length == 0 || !(char.IsDigit(suffix[0]) || suffix[0] == '.' || suffix[0] == '-')) continue;
                        var target = Get(Stone + dir + "/" + code + suffix.Substring(0, suffix.Length - ".png".Length));
                        if (target == null || !Ours(target)) continue;
                        var src = Pixels(a);
                        if (src == null) continue;
                        var png = StoneRecolour.EncodePng(StoneRecolour.Transfer(src.Value.px, from.Value, to.Value, gravel), src.Value.w, src.Value.h);
                        Replace(target, png, origins);
                        made.Add(png);
                        count++;
                    }
                    if (made.Count == 0) continue;
                    // Earth drew more alternates here than vanilla has (drystone 7-8): they repeat the recoloured ones,
                    // so every alternate in the folder has vanilla's look.
                    int extra = 0;
                    foreach (var a in assets.GetManyInCategory("textures", Stone + dir + "/" + code, "game", false))
                    {
                        string suffix = a.Location.Path.Substring(("textures/" + Stone + dir + "/" + code).Length);
                        if (suffix.Contains('/') || !(suffix.Length > 0 && (char.IsDigit(suffix[0]) || suffix[0] == '.' || suffix[0] == '-'))) continue;
                        if (!Ours(a) || (a.Origin is RegeneratedOrigin)) continue;
                        Replace(a, made[extra++ % made.Count], origins);
                    }
                }
                report.Add($"{code} from {reference} ({count})");
            }
            bitmaps.Clear();
            if (report.Count > 0)
                Mod.Logger.Notification("Earth stone textures: crafted stone of Earth's rocks drawn as vanilla draws its own (shared template, rock palette): {0}.", string.Join(", ", report));
        }

        /// <summary>Vanilla's crushed minerals: their templates share one drawing, recoloured per mineral.</summary>
        static readonly string[] CrushedTemplates = ReadStoneList("crushed");

        static string Crushed(IAssetManager assets, System.Func<IAsset, (int[] px, int w, int h)?> pixels,
            Dictionary<IAssetOrigin, RegeneratedOrigin> origins)
        {
            const string dir = "item/resource/crushed/";
            var refs = new Dictionary<string, StoneRecolour.Palette>(StringComparer.Ordinal);
            foreach (string name in CrushedTemplates)
            {
                var a = assets.TryGet(new AssetLocation("game", "textures/" + dir + name + ".png"));
                if (a == null || pixels(a) is not { } b) continue;
                refs[name] = StoneRecolour.Measure(new[] { b.px });
            }
            if (refs.Count == 0) return null;
            var made = new List<string>();
            foreach (var a in assets.GetManyInCategory("textures", dir, "earth", true).OrderBy(a => a.Location.Path, StringComparer.Ordinal))
            {
                string name = a.Location.Path.Substring(("textures/" + dir).Length);
                if (name.Contains('/') || !name.EndsWith(".png", StringComparison.Ordinal) || a.Location.Domain != "earth" || a.Origin is RegeneratedOrigin) continue;
                if (pixels(a) is not { } own) continue;
                var to = StoneRecolour.Measure(new[] { own.px });
                string reference = StoneRecolour.Nearest(refs, to);
                if (pixels(assets.TryGet(new AssetLocation("game", "textures/" + dir + reference + ".png"))) is not { } src) continue;
                Replace(a, StoneRecolour.EncodePng(StoneRecolour.Transfer(src.px, refs[reference], to), src.w, src.h), origins);
                made.Add(name.Substring(0, name.Length - 4) + " from " + reference);
            }
            return made.Count > 0 ? string.Join(", ", made) : null;
        }

        /// <summary>Puts generated PNG data into the asset, and an origin that hands the same data back if the game reloads it.</summary>
        static void Replace(IAsset asset, byte[] png, Dictionary<IAssetOrigin, RegeneratedOrigin> origins)
        {
            var inner = asset.Origin is RegeneratedOrigin r ? r.Inner : asset.Origin;
            if (!origins.TryGetValue(inner, out var origin)) origins[inner] = origin = new RegeneratedOrigin(inner);
            origin.Data[asset.Location] = png;
            asset.Data = png;
            asset.Origin = origin;
        }

        sealed class RegeneratedOrigin : IAssetOrigin
        {
            public readonly IAssetOrigin Inner;
            public readonly Dictionary<AssetLocation, byte[]> Data = new Dictionary<AssetLocation, byte[]>();
            public RegeneratedOrigin(IAssetOrigin inner) { Inner = inner; }
            public string OriginPath => Inner.OriginPath;
            public void LoadAsset(IAsset asset) { if (Data.TryGetValue(asset.Location, out var d)) asset.Data = d; else Inner.LoadAsset(asset); }
            public bool TryLoadAsset(IAsset asset) { if (Data.TryGetValue(asset.Location, out var d)) { asset.Data = d; return true; } return Inner.TryLoadAsset(asset); }
            public List<IAsset> GetAssets(AssetCategory category, bool shouldLoad = true) => Inner.GetAssets(category, shouldLoad);
            public List<IAsset> GetAssets(AssetLocation baseLocation, bool shouldLoad = true) => Inner.GetAssets(baseLocation, shouldLoad);
            public bool IsAllowedToAffectGameplay() => Inner.IsAllowedToAffectGameplay();
            public bool TryResolveAsset(string filePath, out IAsset asset) => Inner.TryResolveAsset(filePath, out asset);
        }

        /// <summary>Explicit, so that moving a file cannot reorder the systems that shared the default 0.1.</summary>
        public override double ExecuteOrder() => 0.100006;

        /// <summary>One list (rock or crushed) of the embedded data/stone-recolour-1.tsv, in order.</summary>
        static string[] ReadStoneList(string wanted)
        {
            var table = TsvTable.Open("stone-recolour-1.tsv", "list\tname");
            var names = new HashSet<string>();
            return table.Rows(f =>
            {
                string name = table.Name(f[1]);
                if (f[0] != "rock" && f[0] != "crushed") throw table.Error($"unknown list '{f[0]}'");
                if (f[0] != wanted) return null;
                if (!names.Add(name)) throw table.Error($"'{name}' appears twice in the {wanted} list");
                return name;
            });
        }
    }
}
