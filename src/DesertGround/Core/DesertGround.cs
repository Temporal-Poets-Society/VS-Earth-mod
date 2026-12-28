using System;

namespace EarthMap.Core
{
    /// <summary>EA-0251: what lies on top in a desert, yellow sand or the bare local rock. See src/DesertGround/README.md.</summary>
    public static class DesertGround
    {
        public const int RulesVersion = 1;

        public enum Kind { SandSea, Rocky, SomeRock, SandPlain }

        // How far over the land around rock lies bare, in spreads of that land. With heights spread evenly about their mean, -0.15 bares
        // just over half of a rocky desert and 0.7 a quarter of one with some rock: chosen on pictures of Egypt and Syria (EA-0251).
        const double RockyFrom = -0.15, SomeRockFrom = 0.7;
        // The edge of a step is bare this much lower down: wind and water take its sand first.
        const double EdgeLower = 0.6;
        // Low ground keeps its sand also on the edge of a step.
        const double LowGround = -0.9;
        // Land flatter than this (m) counts as this rough, so a rise of a metre on a plain is no hilltop.
        const double LeastSpread = 2;
        // The border of rock and sand wavers by this much to either side.
        const double Rough = 0.25;

        /// <summary>The kind of desert, from the soil group (SoilGrids) and the sediment unit (GUM); null where a map has nothing.</summary>
        public static Kind KindAt(string soil, string sediment)
        {
            bool rockMapped = sediment is { Length: > 0 } && sediment[0] == 'R';
            if (Topsoil.WindBlownSand(sediment)) return Kind.SandSea;
            if (soil == "Arenosols") return rockMapped ? Kind.Rocky : Kind.SandSea;
            if (soil == "Leptosols") return Kind.Rocky;
            return rockMapped ? Kind.SomeRock : Kind.SandPlain;
        }

        /// <summary>How high a place stands in the land around it, in that land's spreads: 0 at its mean.</summary>
        public static double Standing(in LocalRelief land) => (land.Smooth - land.Mean) / Math.Max(land.Relief, LeastSpread);

        /// <summary>Whether the rock lies bare.</summary>
        /// <param name="standing"><see cref="Standing"/>; NaN where the heights are too coarse to tell.</param>
        /// <param name="edge">The column stands at the top of a step.</param>
        /// <param name="noise">Smooth noise, 0 to 1.</param>
        public static bool BareRock(Kind kind, double standing, bool edge, double noise)
        {
            if (kind is Kind.SandSea or Kind.SandPlain) return false;
            if (double.IsNaN(standing)) return edge && kind == Kind.Rocky;
            if (standing < LowGround) return false;
            double from = (kind == Kind.Rocky ? RockyFrom : SomeRockFrom) - (edge ? EdgeLower : 0);
            return standing + (2 * noise - 1) * Rough > from;
        }
    }
}
