using System;
using System.Reflection;
using HarmonyLib;

namespace EarthMap
{
    /// <summary>The rule of src/MiddleLand: at an Earth world's start the game makes one land column at the middle of the map, not 49.</summary>
    internal static class OneMiddleColumn
    {
        /// <summary>The game's own width, in columns. Another is the server owner's choice (servermagicnumbers.json) and stays.</summary>
        internal const int GameWidth = 7;

        /// <summary>The game's number while it stands at 1, else null. The game has it once for the whole process, so whatever world is
        /// opened next would get it too.</summary>
        static FieldInfo asked;

        /// <summary>Before the game makes that land. The line for the log when this game version keeps the number otherwise, else null.</summary>
        internal static string Ask() => Ask(AccessTools.TypeByName("Vintagestory.Server.MagicNum"));

        internal static string Ask(Type numbers)
        {
            PutBack();
            var width = numbers?.GetField("SpawnChunksWidth", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (width?.FieldType != typeof(int) || width.IsLiteral || width.IsInitOnly)
                return "Earth: starts take a few seconds longer: this game version has no MagicNum.SpawnChunksWidth to set, so the game makes the land at the middle of the map, which nobody sees.";
            if ((int)width.GetValue(null) != GameWidth) return null;
            width.SetValue(null, 1);
            asked = width;
            return null;
        }

        /// <summary>Once the game has made it, and when the server ends.</summary>
        internal static void PutBack()
        {
            asked?.SetValue(null, GameWidth);
            asked = null;
        }
    }
}
