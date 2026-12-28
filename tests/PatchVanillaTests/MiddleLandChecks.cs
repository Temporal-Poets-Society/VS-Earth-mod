using EarthMap;
using HarmonyLib;
using Vintagestory.API.Config;

// One land column at the middle of the map (src/MiddleLand), against the game's own number and the method that reads it.
static partial class Checks
{
    static class NumbersOfAnotherGame { public const int SpawnChunksWidth = 7; }

    static void MiddleLand()
    {
        int before = checks;
        // the game's class reads servermagicnumbers.json when first used, and writes it where there is none: not the player's
        string own = GamePaths.DataPath, folder = Directory.CreateTempSubdirectory("earth-middle-land").FullName;
        GamePaths.DataPath = folder;
        try
        {
            var width = AccessTools.Field(AccessTools.TypeByName("Vintagestory.Server.MagicNum"), "SpawnChunksWidth");
            int Now() => (int)width.GetValue(null);
            int found = Now();
            try
            {
                width.SetValue(null, OneMiddleColumn.GameWidth);
                Check(OneMiddleColumn.Ask() == null && Now() == 1, "the game's 7 becomes 1");
                Check(OneMiddleColumn.Ask() == null && Now() == 1, "asked again (a start after one that stopped): still 1");
                OneMiddleColumn.PutBack();
                Check(Now() == OneMiddleColumn.GameWidth, "and 7 again afterwards");
                foreach (int owners in new[] { 1, 3, 11 })
                {
                    width.SetValue(null, owners);
                    Check(OneMiddleColumn.Ask() == null && Now() == owners, "an owner's width of " + owners + " stays");
                    OneMiddleColumn.PutBack();
                    Check(Now() == owners, "an owner's width of " + owners + " stays afterwards too");
                }
                width.SetValue(null, OneMiddleColumn.GameWidth);
                Check(OneMiddleColumn.Ask(null) != null && OneMiddleColumn.Ask(typeof(NumbersOfAnotherGame)) != null && Now() == OneMiddleColumn.GameWidth, "a game version without the number: a line, and nothing changed");
            }
            finally { width.SetValue(null, found); }
            Check(PatchProcessor.ReadMethodBody(AccessTools.Method(SupplierType, "InitWorldgenAndSpawnChunks")).Any(i => width.Equals(i.Value)), "the game reads the number where it makes that land");
        }
        finally { GamePaths.DataPath = own; Directory.Delete(folder, true); }
        Console.WriteLine("  the middle of the map: " + (checks - before) + " checks");
    }
}
