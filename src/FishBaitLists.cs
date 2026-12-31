using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// HY-0075: an animal that names no baits takes none, instead of stopping all fishing. When the game chooses what bites, it asks every animal of
    /// the place whose kind lives by the game's animal maps (as fish do) for its baitTags, and fails if there are none; the float then fails on every
    /// tick and nothing ever bites there, in rivers, lakes and the sea. The game's own fish all name their baits; the fish of some other mods don't.
    /// Such an animal gets an empty list here: the game passes over it and the rest bite. Nothing else about it changes.
    /// </summary>
    static class FishBaitLists
    {
        const string Key = "baitTags";

        /// <summary>Gives every animal the game may ask an empty list if it has none, and returns those that got one.</summary>
        internal static List<AssetLocation> Complete(IEnumerable<EntityProperties> types)
        {
            var completed = new List<AssetLocation>();
            foreach (var type in types)
            {
                if (!Asked(type?.Server?.SpawnConditions) || type.Attributes?[Key].Token is JArray) continue;
                var own = type.Attributes?.Token is JObject all ? (JObject)all.DeepClone() : new JObject();
                own[Key] = new JArray();
                type.Attributes = new JsonObject(own);
                completed.Add(type.Code);
            }
            return completed;
        }

        /// <summary>Whether the game takes the animal for one that may bite: it has a map code (EntityBobber.getRandomFishEntityProperties).</summary>
        static bool Asked(SpawnConditions spawn) => (spawn?.Climate?.MapCode ?? spawn?.Runtime?.MapCode ?? spawn?.Worldgen?.MapCode) != null;
    }

    /// <summary>Completes the lists once every mod has loaded its animals and changed them, before anyone can fish.</summary>
    public sealed class FishBaitListsSystem : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api) => api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
        {
            var completed = FishBaitLists.Complete(api.World.EntityTypes);
            if (completed.Count > 0) Mod.Logger.Notification("Fishing: {0} kinds of animals name no baits, which would stop every bite near them; they now take none: {1}", completed.Count, string.Join(", ", completed));
        });

        /// <summary>After Earth's other systems, on which it does not depend.</summary>
        public override double ExecuteOrder() => 0.100009;
    }
}