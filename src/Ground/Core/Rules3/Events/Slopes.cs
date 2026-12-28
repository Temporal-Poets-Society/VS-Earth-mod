using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>Moves cover from crests and steep slopes to hollows, except under mantling deposits.</summary>
    public sealed class Slopes : EvidenceEvent
    {
        /// <summary>The relief factor is raised to this power (1: as rules 1 and 2).</summary>
        public readonly double ReliefExponent = 1;
        readonly GroundReliefRules relief;

        internal Slopes(JsonElement e, IReadOnlyDictionary<string, GroundDeposit> deposits, GroundReliefRules relief) : base(GroundEventKind.Slopes, e, deposits)
        {
            this.relief = relief;
            if (e.TryGetProperty("reliefExponent", out var re)) ReliefExponent = re.GetDouble();
            if (!(ReliefExponent > 0 && ReliefExponent <= 1)) throw new FormatException("ground rules 3: slopes.reliefExponent must be in (0, 1]");
        }

        internal double Factor(in GroundContext c, in GroundSample s)
        {
            if (s.Plan.Youngest is { MovedByRelief: false } || !relief.Applies(c.Data, c.Seed, c.Lat, c.Lon, c.Place, s.Soil)) return 1;
            double f = relief.Factor(c.Place);
            return ReliefExponent != 1 && f != 1 ? Math.Pow(f, ReliefExponent) : f;
        }
    }
}
