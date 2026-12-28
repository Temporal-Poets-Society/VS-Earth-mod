using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>
    /// (EA-0388, decision 0124) Where animals live as around 1318, Flocks' birds come by the game's own spawning only, which the ranges
    /// hold. Its passing and landing flocks are placed by its own code, by season and latitude round each player, wherever on Earth
    /// that is. The mod's own species files turn them off, in memory. Its geese, mallards and herons come in spring and leave in autumn,
    /// its other birds stay all year, as the mod means it; the seasons are put on the game's calendar.
    /// </summary>
    public static class FlocksOnlySpawn
    {
        public const string ModId = "flocks", Folder = "config/flocks-species/";
        /// <summary>The mod's fields (its Species class): flocks that pass over a player on a day of migration; whether flocks
        /// fly in to land in spring.</summary>
        public const string PassingFlocks = "maxFlocksPerDay", LandingFlocks = "arriveInFlocks";

        /// <summary>No flocks of the mod's own making. A field the file leaves out has the mod's default (two flocks a day, landing
        /// flocks), so both are written. False when the file doesn't have the field the mod is known by.</summary>
        public static bool NoFlocks(JObject bird)
        {
            bool known = bird[PassingFlocks] != null;
            bird[PassingFlocks] = 0;
            bird[LandingFlocks] = false;
            return known;
        }

        /// <summary>Where spring begins in the game's year, which begins on 1 January (GameCalendar.GetSeason). The mod's seasons are
        /// shares of a year that begins in spring, but it reads them on the game's year, so its birds come and go 2.6 months early.</summary>
        public const double SpringBegins = .2164;
        /// <summary>The birds that are there for a season, and when it starts and ends in their files (0.22.1 to 0.22.3). Only these numbers
        /// are moved: others may be the mod's own correction.</summary>
        static readonly Dictionary<string, (double Spring, double Autumn)> Seasons = new() { ["goose"] = (.03, .62), ["mallard"] = (0, .72), ["heron"] = (0, .9) };
        /// <summary>The mod's fields: its birds are there from the first to the third; the other two end the weeks of migration.</summary>
        static readonly string[] SeasonFields = { "springStart", "springEnd", "autumnStart", "autumnEnd" };

        /// <summary>The bird's season counted from spring, as the mod means it. False when it is left as it is.</summary>
        public static bool SeasonFromSpring(JObject bird)
        {
            if (!Seasons.TryGetValue((string)bird["code"] ?? "", out var season) || !Is("springStart", season.Spring) || !Is("autumnStart", season.Autumn)) return false;
            foreach (string field in SeasonFields)
                if (bird[field] != null) bird[field] = Math.Round((double)bird[field] + SpringBegins, 4);
            return true;

            bool Is(string field, double value) => bird[field] != null && Math.Abs((double)bird[field] - value) < 1e-6;
        }

        /// <summary>After the game's patches (order 0.05) and before the mod reads its files (0.1), so from a mod system between
        /// them; the caller has seen that the world is Earth with animals as around 1318.</summary>
        public static void Apply(ICoreAPI api)
        {
            int birds = 0;
            bool any = false;
            var moved = new List<string>();
            foreach (var asset in api.Assets.GetMany(Folder, ModId))
            {
                try
                {
                    var bird = JObject.Parse(asset.ToText());
                    bool known = NoFlocks(bird), season = SeasonFromSpring(bird);
                    asset.Data = Encoding.UTF8.GetBytes(bird.ToString());
                    asset.IsPatched = true; // as the game marks a patched file, so that it is not read from disk again
                    any |= known;
                    if (season) moved.Add((string)bird["code"]);
                    birds++;
                }
                catch (Exception e) { api.Logger.Warning("Earth fauna compatibility: {0} can't be read ({1}); flocks of this bird may still come, outside its range too.", asset.Location, e.Message); }
            }
            if (any) api.Logger.Notification("Earth fauna compatibility: {0} birds of Flocks only spawn, in their ranges; no flocks pass over or fly in to land (Animals: As around 1318).", birds);
            if (any && moved.Count == Seasons.Count) api.Logger.Notification("Earth fauna compatibility: the seasons of Flocks' {0} are counted from spring.", string.Join(", ", moved));
            else if (any) api.Logger.Warning("Earth fauna compatibility: Flocks' seasons aren't as they were in 0.22.3; counted from spring: {0}. The others come and go by its own dates.", moved.Count == 0 ? "none" : string.Join(", ", moved));
            if (!any) api.Logger.Warning("Earth fauna compatibility: Flocks' species files aren't as they were in 0.22.3; its flocks may still come, outside their ranges too.");
        }

        public static bool Installed(ICoreAPI api) => api.ModLoader.Mods.Any(m => m.Info.ModID == ModId);
    }
}