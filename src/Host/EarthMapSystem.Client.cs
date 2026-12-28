using System;
using System.Globalization;
using System.IO;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace EarthMap
{
    /// <summary>
    /// EarthMapSystem on a client: the server's parameters received, the client's climate model and sea level from them,
    /// and the sea level put back when the client leaves (EA-0089: split from EarthMapSystem.cs, no change).
    /// </summary>
    public partial class EarthMapSystem
    {
        // ------------------------------------------------------------------------------------------ client

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType<EarthParams>()
                .SetMessageHandler<EarthParams>(OnParams);
            StartSeasonsClient(api);
            api.Event.OnGetClimate += climateHooks.OnGetClimate;
            // (EA-0248) the New world screen's list stops carrying "Make an Earth world" over, from a launch's first world on:
            // no mod code runs on the main menu before it (that world is told instead, EarthWorldOptions.BoxNotice)
            if (!newWorldBoxBound)
                newWorldBoxBound = PatchVanilla.Binder(api, Mod, PatchVanilla.NewWorldBoxTable, PatchVanilla.Feature.NewWorldBox)(new HarmonyLib.Harmony("earth.newworldbox"));
        }

        /// <summary>The New world screen's hook is in: for the process, as the screen is used after this system is gone.</summary>
        static bool newWorldBoxBound;

        void OnParams(EarthParams p)
        {
            // (EA-0144) a world's params start its monthly temperature layer afresh: the server sends its tiles after this
            ResetClientSeasons();
            // (EA-0432) params no Earth server sends (it repairs its own): this side runs as in a world without Earth, and no
            // climate table, model or shader is built from them
            string refused = p.ClientRefusal();
            if (refused.Length > 0)
            {
                Mod.Logger.Error("Earth Map: the server sent world parameters this game can't use ({0}); Earth's climate, weather and seasons are off for this world.", refused);
                p.Enabled = false;
            }
            // (no provider check here: the required providers are server-side, RequiredMods, and the server checked them)
            Params = p;
            if (!p.Enabled)
            {
                Model = null;
                ClimateLapse.Use(this, null);
                astraTerra.Clear();
                root.SetSky(null);
                RestoreSeaLevel();
                RaiseParamsReady(p);
                return;
            }
            UseSkyLongitude(p, capi);
            astraTerraLook.Suggest(capi, Mod.Logger);
            try
            {
                Data ??= LoadData(false);
                p.ConfigureClimateData(Data);
                ReportMissingClimateData(p, "the live temperatures here differ from the server's", "the live temperatures here differ from the server's");
                Model = EarthModelBuilder.Client(p, Data);
                // vanilla's client never sets this (its GetRainFall reads it): the world's own sea level, also a lowered one;
                // the value before is put back when this client leaves (CR-L4: a client that joins a non-Earth server next, in the
                // same process, would keep Earth's level, as vanilla resets it only on a server)
                seaLevelBefore ??= Climate.Sealevel;
                Climate.Sealevel = p.SeaLevel;
                UseClimateRules(p, Model);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not load the Earth climate data: {0}", e.Message);
            }
            RaiseParamsReady(p);
        }

        /// <summary>Client: the sea level vanilla's climate had before this client set the world's own (null while unset).</summary>
        int? seaLevelBefore;

        void RestoreSeaLevel()
        {
            if (seaLevelBefore is int before) Climate.Sealevel = before;
            seaLevelBefore = null;
        }
    }
}
