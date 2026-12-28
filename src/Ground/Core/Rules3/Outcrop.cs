using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace EarthMap.Core
{
    // SGU soil-map shares leave part of thin-cover cells bare; the thinnest ground in each patch becomes bare first.
    sealed class Outcrop
    {
        readonly HashSet<string> deposits;
        readonly double cellDegrees;
        readonly (double From, double Share)[] byMetres;

        internal Outcrop(JsonElement e, IReadOnlyDictionary<string, GroundDeposit> known)
        {
            deposits = new HashSet<string>(e.GetProperty("deposits").EnumerateArray().Select(x => x.GetString()), StringComparer.Ordinal);
            foreach (var d in deposits) if (!known.ContainsKey(d)) throw new KeyNotFoundException("ground rules 3: thickness.outcrop names undefined deposit '" + d + "'");
            cellDegrees = e.GetProperty("cellDegrees").GetDouble();
            if (!(cellDegrees > 0)) throw new FormatException("ground rules 3: thickness.outcrop.cellDegrees must be positive");
            byMetres = e.GetProperty("byMetres").EnumerateArray().Select(x => (x[0].GetDouble(), x[1].GetDouble())).ToArray();
            for (int i = 0; i < byMetres.Length; i++)
                if (!(byMetres[i].Share >= 0 && byMetres[i].Share <= 1) || i > 0 && !(byMetres[i].From > byMetres[i - 1].From))
                    throw new FormatException("ground rules 3: thickness.outcrop.byMetres must rise in metres, with shares from 0 to 1");
        }

        internal double ShareAt(double metres)
        {
            double s = 0;
            foreach (var (from, share) in byMetres) if (metres >= from) s = share;
            return s;
        }

        internal bool Bare(in GroundContext c, in GroundSample s)
        {
            if (c.Place.Surface != GroundSurface.Land || s.Plan.Count == 0 || !deposits.Contains(s.Plan.Youngest.Name)) return false;
            double share = ShareAt(s.QuaternaryMetres);
            return share > 0 && Patches.Unit(c.Lat, c.NoiseLon, c.Seed, cellDegrees, 7411, 7413, 7417) < share;
        }
    }
}
