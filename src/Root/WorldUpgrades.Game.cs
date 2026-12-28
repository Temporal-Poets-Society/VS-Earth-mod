using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace EarthMap
{
    /// <summary>WorldUpgrades in the game: the save's data, the world's options, the Earth data (loaded on first use), the
    /// server's run phases and save event, and ModConfig/earth.json (EA-0088).</summary>
    sealed class GameUpgradeHost : IUpgradeHost
    {
        readonly EarthRoot root;
        readonly ICoreServerAPI sapi;
        readonly Func<Core.EarthData> data;

        public GameUpgradeHost(EarthRoot root, ICoreServerAPI sapi, Func<Core.EarthData> data)
        {
            this.root = root;
            this.sapi = sapi;
            this.data = data;
        }

        public EarthMapConfig Config => root.Config;
        public void Store(EarthParams p) => sapi.WorldManager.SaveGame.StoreData(EarthParams.SaveKey, SerializerUtil.Serialize(p));
        public void SaveParams() => root.SaveParams();
        public string CanalCodes() => WorldOptions.CanalCodes(sapi.WorldManager.SaveGame.WorldConfiguration);
        public int ClimateFixAvailable => data().ClimateFixAvailable;
        public string PeakCatalogSignature() => data().ReadPeaks()?.Signature;
        public int CoastsFor(Core.EarthGeometry geo, bool islands) => WorldParamsBuilder.Coasts(root.Config, geo, islands);
        public void OnRunGame(Action handler) => sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, handler);
        public void AddSaveHandler(Action handler) => sapi.Event.GameWorldSave += handler;
        public void RemoveSaveHandler(Action handler) => sapi.Event.GameWorldSave -= handler;
        public void ResetFlags(EarthMapConfig session, Action<EarthMapConfig> reset, string names, ILogger log)
            => EarthConfigStore.ResetFlags(sapi, session, reset, names, log);
    }
}
