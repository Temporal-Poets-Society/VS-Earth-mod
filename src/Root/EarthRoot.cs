using System;
using EarthMap.Core;
using Vintagestory.API.Common;

namespace EarthMap
{
    /// <summary>One side's per-world state, shared with its adapters; one root per EarthMapSystem instance, which alone
    /// writes it.</summary>
    internal sealed class EarthRoot
    {
        /// <summary>This side's API (set at EarthMapSystem.Start).</summary>
        public ICoreAPI Api { get; internal set; }

        /// <summary>The world's parameters on this side; null until the server's WorldReady completes or the client's parameters arrive.</summary>
        public EarthParams Params { get; internal set; }

        /// <summary>The Earth data loaded on this side.</summary>
        public EarthData Data { get; internal set; }

        /// <summary>Server: the full terrain model. Client: climate only.</summary>
        public TerrainModel Model { get; internal set; }

        /// <summary>The monthly temperature layer: the server's file, or the tiles a player's game was sent. Null where the
        /// world's SeasonRules are 0 or the file isn't here this session.</summary>
        public SeasonData Seasons { get; internal set; }

        /// <summary>The monthly temperature layer as the model reads it, over <see cref="Seasons"/>; null where there is none,
        /// and the live temperature then keeps seasons rules 0's shape.</summary>
        public ISeasonLayer SeasonLayer
        {
            get
            {
                var data = Seasons;
                if (data == null) return null;
                var layer = seasonLayer;
                if (layer == null || !ReferenceEquals(layer.Data, data)) seasonLayer = layer = new SeasonDataLayer(data);
                return layer;
            }
        }
        SeasonDataLayer seasonLayer;

        /// <summary>By how many degrees each month normally differs from the place's year, while the live temperature follows the layer; else null.</summary>
        public double[] NormalMonths(double lat, double lon) => Params is { Enabled: true, RealSeasons: true, SeasonRules: >= 1 } ? SeasonDataLayer.Swing(SeasonLayer, lat, lon) : null;

        /// <summary>Server: earth.json as this start loaded it; null on a client.</summary>
        public EarthMapConfig Config { get; internal set; }

        /// <summary>The sky's longitude from the world's layout (EarthMapSystem sets it with the params, clears it at the end).</summary>
        readonly SkyLongitude sky = new();

        /// <summary>Degrees east (-180..180) of the sky's meridian at world X, or null when Earth Map is not active in this
        /// world. Both sides, any thread.</summary>
        public double? LongitudeAt(double x) => sky.At(x);

        /// <summary>Raised when this side's parameters are set.</summary>
        public event System.Action<EarthParams> ParamsReady;

        internal void SetSky(EarthGeometry geometry) => sky.Set(geometry);

        /// <summary>Each handler in subscription order; one that throws is logged and the next still runs.</summary>
        internal void RaiseParamsReady(EarthParams p, ILogger log)
        {
            var handlers = ParamsReady;
            if (handlers == null || p == null) return;
            foreach (System.Action<EarthParams> h in handlers.GetInvocationList())
            {
                try { h(p); }
                catch (Exception e) { log.Error("Earth Map: a system failed when the world's parameters were ready: {0}", e); }
            }
        }

        internal void ClearParamsReady() => ParamsReady = null;

        public System.Threading.CancellationToken Stopping { get; internal set; }
        /// <summary>Server: whether Earth created this world's params in this start (ResolveParams' fresh world), set at
        /// WorldReady. Unlike SaveGame.IsNew also true on the second start of a new world whose first start stopped before
        /// its params were stored: every "decided once for a new world" choice after WorldReady asks this (review A1).</summary>
        public bool CreatedThisStart { get; internal set; }
        public Vintagestory.API.Server.ICoreServerAPI ServerApi { get; internal set; }

        /// <summary>Server: Earth's lines on the single-player loading screen, within the room it has (EA-0249); set at
        /// StartServerSide (Core.LoadingScreenLines).</summary>
        public Action<string, bool> Screen { get; internal set; }

        public void SaveParams()
        {
            if (ServerApi != null && Params?.Enabled == true) ServerApi.WorldManager.SaveGame.StoreData(EarthParams.SaveKey, Vintagestory.API.Util.SerializerUtil.Serialize(Params));
        }

        /// <summary>Server: WorldOptions.IsNewWorld as this start found the save (at StartServerSide, before any mod's
        /// WorldReady step stored anything in it). From WorldReady on this, not IsNewWorld: by Earth's WorldReady step
        /// Cylinder World has stored its record for a world it sets up as new.</summary>
        public bool NewWorldAtStart { get; internal set; }
    }
}
