using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>What a group of neighbouring crossings gets: its bridges, the stretches taken off the file's roads and the new
    /// ways laid instead.</summary>
    sealed class BridgePlan
    {
        /// <summary>One recorded crossing: the piece by its tile and place in it, and the piece's vertex.</summary>
        public readonly record struct Crossing(int Tile, int Piece, int Vertex);

        /// <summary>Where a stretch taken off a road meets its new way: the point and the road's top block there; Y is -1 where
        /// no way goes on.</summary>
        public readonly record struct Joint(double X, double Z, int Y)
        {
            public static readonly Joint None = new(0, 0, -1);
        }

        /// <summary>A stretch of one of the file's pieces that is not laid, in blocks along the piece.</summary>
        public readonly record struct Cut(int Tile, int Piece, double From, double To, Joint Start, Joint End);

        /// <summary>A new way; one height for each of its stations, or null over a bridge, whose own blocks carry the road.</summary>
        public sealed record NewWay(RoadRules.Way Way, IReadOnlyList<(double X, double Z)> Points, short[] Heights);

        public readonly Dictionary<Crossing, RoadBridges.Bridge> Bridges = new();
        public readonly List<Cut> Cuts = new();
        public readonly List<NewWay> Ways = new();
        /// <summary>Why a crossing got no bridge.</summary>
        public readonly Dictionary<Crossing, string> Refused = new();
    }
}
