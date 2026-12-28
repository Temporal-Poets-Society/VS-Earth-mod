namespace EarthMap.Core
{
    /// <summary>
    /// What the rules say about a point: its GLiM and GUM classes (<see cref="GlimClass"/>, <see cref="GumClass"/>; from the
    /// 0.5° grid, or rules 4's 30″ set for the rock), the profile, the province that chose it, and where it came from.
    /// </summary>
    public readonly struct GeologySample
    {
        public readonly byte Lithology, Sediment;
        public readonly GeologyProfile Profile;
        public readonly string Province, Source;
        public readonly bool OutsideEarth;
        /// <summary>Rules 2 and later: the class was borrowed from the nearest mapped cell (a gap or cover fill, or rules 4's
        /// bedrock under cover).</summary>
        public readonly bool Filled;
        public GeologySample(byte rock, byte cover, GeologyProfile profile, string province, string source, bool outside = false, bool filled = false)
        { Lithology = rock; Sediment = cover; Profile = profile; Province = province; Source = source; OutsideEarth = outside; Filled = filled; }

        /// <summary>Earth lays this point's rock (a regional profile on Earth).</summary>
        public bool HasRegionalBedrock => !OutsideEarth && Profile != null && Profile.Regional;
        /// <summary>GUM Op: mapped peat.</summary>
        public bool MappedPeat => Sediment == GumClass.Op;
        /// <summary>GUM Ps: mapped salt.</summary>
        public bool MappedSalt => Sediment == GumClass.Ps;
        /// <summary>GUM classes 0.12 read as fine sediment: Al, Ea, El, Er, Gl, Lu, Mu, Op, Yd, Yl, Ym, Ys.</summary>
        public bool FineSediment => Sediment is GumClass.Al or GumClass.Ea or GumClass.El or GumClass.Er or GumClass.Gl or GumClass.Lu or GumClass.Mu
            or GumClass.Op or GumClass.Yd or GumClass.Yl or GumClass.Ym or GumClass.Ys;
        /// <summary>GUM 1 to 8: the alluvial (A*) and colluvial (C*) classes, which 0.12 read together as alluvium.</summary>
        public bool AlluvialOrColluvial => Sediment is >= GumClass.Ae and <= GumClass.Cu;
        /// <summary>GUM 15 to 20: the glacial classes (G*).</summary>
        public bool Glacial => Sediment is >= GumClass.Gf and <= GumClass.Gu;
    }
}
