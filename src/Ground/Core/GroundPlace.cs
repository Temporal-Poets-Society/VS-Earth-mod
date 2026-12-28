namespace EarthMap.Core
{
    /// <summary>What the column's top is: dry land, beach, a sea or lake floor, or a river bed.</summary>
    public enum GroundSurface { Land, Beach, Water, RiverBed }

    /// <summary>River-water kind; Unknown away from rivers or when terrain flags do not specify one.</summary>
    public enum ReachWater : byte { Unknown, Slack, Flowing, Rapid }

    /// <summary>Game-provided elevation in metres, surface, river and regional-rock context for a column.</summary>
    public struct GroundPlace
    {
        public double Elevation;
        public GroundSurface Surface;
        public bool Lake, NearRiver, RegionalRock;
        /// <summary>True on arid ground where dry land has no topsoil; false when the game supplies no value.</summary>
        public bool Arid;
        /// <summary>True in a river's natural floodplain, where arid ground keeps topsoil except under wind-blown sand.</summary>
        public bool Floodplain;
        /// <summary>OSM shore material class (0 for beach sand); shore rules 2 also classify submerged shallows.</summary>
        public byte Shore;
        /// <summary>Shore rules 2: a foredune's height above the water beside it (blocks), so its sand reaches down to the
        /// beach and the step up from it is sand; 0 elsewhere.</summary>
        public int ShoreRiseBlocks;
        /// <summary>The world's shore rules (EarthParams.ShoreRules, Core.ShoreMaterial.RulesVersion): 3 makes a shore on thin
        /// glacial till bare rock where OSM maps no beach (<see cref="GroundFloors.ShoreSubstrate"/>); 0 where the game doesn't
        /// say.</summary>
        public int ShoreRules;
        /// <summary>Relief and Slope are known (GroundRelief): metres above the mean ground within the rules' radius
        /// (negative in hollows and valleys), and rise over run.</summary>
        public bool HasRelief;
        public double Relief, Slope;
        /// <summary>The mean of <see cref="GroundColumns.ReliefWeight"/> over the neighbourhood (GroundRelief's norm); 0 or less: 1.</summary>
        public double ReliefNorm;
        /// <summary>The ground rules the world was made with (EarthParams.GroundColumns), for a rule's <c>rules</c> condition;
        /// 0 where the game doesn't say (tests), which no versioned rule matches.</summary>
        public int GroundRules;
        /// <summary><see cref="TMean"/> is known: the yearly mean temperature (°C) at the place's own elevation (the climate
        /// map's sea-level mean less the lapse). Ground rules 2 on land, beaches and river beds.</summary>
        public bool HasTemperature;
        public double TMean;
        /// <summary>Ground rules 3: the coldest month's mean (°C) at the place's own elevation, known with <see cref="TMean"/>
        /// (<see cref="GroundContext.Climate"/>).</summary>
        public double TCold;
        /// <summary>A river column's reach (Unknown elsewhere); ground rules 3 lays the river bed by it.</summary>
        public ReachWater Reach;
        /// <summary>Ground rules 3 on dry land: GLWD v2's share (0-1) of bog and wooded peatland in the place's 0.1° cell
        /// (<see cref="WetlandGrid.Bog"/> and <see cref="WetlandGrid.PeatForest"/>), the peat event's odds; 0 elsewhere and
        /// wherever the game doesn't say.</summary>
        public double PeatShare;
        public static GroundPlace Unknown => new() { Elevation = double.NaN, RegionalRock = true };
        internal string SurfaceName => Surface switch
        {
            GroundSurface.Water => Lake ? "lake" : "sea", GroundSurface.RiverBed => "riverbed", GroundSurface.Beach => "beach", _ => "land",
        };
    }
}
