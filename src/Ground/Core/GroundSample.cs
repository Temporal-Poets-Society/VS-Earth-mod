using System.Globalization;

namespace EarthMap.Core
{
    /// <summary>Stores sampled ground fields and their sources after tile and rule fallback resolution.</summary>
    public struct GroundSample
    {
        public double Lat, Lon;
        public double QuaternaryMetres, BasementMetres, Clay, Ph;
        /// <summary>The cover's name: rules 1-2's recipe (after mapping the source's unit name), or rules 3's youngest deposit.</summary>
        public string Cover;
        public string CoverUnit, Subcrop, SubcropLith, Soil, Seabed, BasementRock, Province, Era;
        public string QSource, BasementSource, CoverSource, SubcropSource, SoilSource, SeabedSource;
        /// <summary>Nearest land unit supplied by GUM's coastal fill on sea floors; null elsewhere.</summary>
        public string CoastUnit;
        /// <summary>The cover-thickness rule that corrected QuaternaryMetres, or null when none did.</summary>
        public string QRule;
        /// <summary>Loose cover below the active layer is frozen (the rules' <c>frozen</c> condition holds).</summary>
        public bool Frozen;
        /// <summary>Earth's regional geology maps rock here, so the default template hands the rock to it.</summary>
        public bool RegionalRock;
        /// <summary>Arid ground: dry land without topsoil.</summary>
        public bool Arid;
        /// <summary>Shore class and the column's height above adjacent water in blocks; 0 when absent.</summary>
        public byte Shore;
        public int ShoreRiseBlocks;
        /// <summary>The world's shore rules (<see cref="GroundPlace.ShoreRules"/>).</summary>
        public int ShoreRules;
        /// <summary>A river column's reach (<see cref="GroundPlace.Reach"/>).</summary>
        public ReachWater Reach;
        /// <summary>The world's ground rules (<see cref="GroundPlace.GroundRules"/>); 0 where the sample was made by hand.</summary>
        internal int GroundRules;
        /// <summary>The longitude the column's noise reads: rules 4 unbroken across ±180° (<see cref="GroundColumnFacts.AcrossDateLine"/>).</summary>
        internal readonly double NoiseLon => GroundColumnFacts.AcrossDateLine(GroundRules) ? GroundTile.UnbrokenLongitude(Lon) : Lon;
        /// <summary>The place's height above the mean ground around it (m) and slope, NaN when unknown; the factor the
        /// rules' relief section applied to the cover thickness (1 when none).</summary>
        public double Relief, Slope, ReliefFactor;
        /// <summary>Rules 1-2: the cover region that chose <see cref="Cover"/>, null when the unit map did (and in rules 3).</summary>
        public string CoverRegion;
        /// <summary>Ground rules 3 built this sample: the cover is the events' deposits (<see cref="Plan"/>), rounded as a
        /// whole column (<see cref="EventCover"/>).</summary>
        public bool Rules3;
        /// <summary>Ground rules 3: the deposits events left, oldest first.</summary>
        public GroundPlan Plan;

        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "cover {0} ({1}, {2}) {3:0.#} m ({4}) over {5}{6} ({7}), basement at {8:0} m ({9}); soil {10} ({11}){12}{13}{14}{15}",
            Cover, CoverUnit ?? "-", CoverSource ?? "rule", QuaternaryMetres, QRule == null ? QSource ?? "rule" : QSource + ", " + QRule, Subcrop ?? "default unit", SubcropLith != null ? " " + SubcropLith : "",
            SubcropSource ?? "rule", BasementMetres, BasementSource ?? "rule", Soil ?? "default", SoilSource ?? "rule",
            double.IsNaN(Clay) ? "" : string.Format(CultureInfo.InvariantCulture, ", clay {0:0} %, pH {1:0.0}", Clay, Ph),
            Seabed != null ? $", seabed {Seabed} ({SeabedSource})" : "", (Frozen ? ", frozen" : "") + (Arid ? ", arid (no topsoil)" : ""),
            Province != null || Era != null ? $"; province {Province ?? "-"}, bedrock era {Era ?? "-"}" : "")
            + (double.IsNaN(Relief) ? "" : string.Format(CultureInfo.InvariantCulture, "; relief {0:+0;-0;0} m, slope {1:0.00}, cover x{2:0.00}", Relief, Slope, ReliefFactor))
            + (Rules3 && Plan.Count > 0 ? "; deposits " + Plan : "");
    }
}
