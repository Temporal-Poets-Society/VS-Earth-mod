using System;
using System.Collections.Generic;

namespace EarthMap.Core
{
    /// <summary>
    /// GLiM's first-level lithology classes as the 0.5° grid numbers them (geology-grids-v1.json's <c>lithology</c>, baked by
    /// tools/bake_geology.py from glim_wgs84_0point5deg; Hartmann &amp; Moosdorf 2012, doi 10.1594/PANGAEA.788537), and the
    /// two-letter codes the 30″ rock set and the rules' litho table use for them. 0 is the grid's no data (the sea).
    /// </summary>
    public static class GlimClass
    {
        public const byte None = 0, Su = 1, Vb = 2, Ss = 3, Pb = 4, Sm = 5, Sc = 6, Va = 7, Mt = 8, Pa = 9, Vi = 10, Wb = 11, Py = 12, Pi = 13, Ev = 14, Nd = 15, Ig = 16;

        /// <summary>The codes' class numbers (the rules' province filters and litho classes name them).</summary>
        public static readonly IReadOnlyDictionary<string, byte> ByCode = new Dictionary<string, byte>(StringComparer.Ordinal)
        {
            ["su"] = Su, ["vb"] = Vb, ["ss"] = Ss, ["pb"] = Pb, ["sm"] = Sm, ["sc"] = Sc, ["va"] = Va, ["mt"] = Mt, ["pa"] = Pa, ["vi"] = Vi, ["wb"] = Wb,
            ["py"] = Py, ["pi"] = Pi, ["ev"] = Ev, ["nd"] = Nd, ["ig"] = Ig,
        };

        /// <summary>Mapped bedrock: not the sea, unconsolidated sediment, water, no data or ice (rules 3's covered fill takes
        /// the nearest such cell).</summary>
        public static bool Bedrock(byte c) => c is not (None or Su or Wb or Nd or Ig);
        /// <summary>Sedimentary rock (unconsolidated, siliciclastic, mixed, carbonate, evaporite): the clay factor's 1.05.</summary>
        public static bool Sedimentary(byte c) => c is Su or Ss or Sm or Sc or Ev;
        /// <summary>Basic volcanic and plutonic rock, which weathers to smectite-rich soil (the clay factor's 1.1).</summary>
        public static bool Mafic(byte c) => c is Vb or Pb;
    }

    /// <summary>
    /// GUM's unconsolidated-sediment classes as the 0.5° grid numbers them (geology-grids-v1.json's <c>sediment</c>, baked
    /// from gum_v1.0_0point5deg; the numbers and codes are GUM's own, docs/research/regional-geology-2026-09-29/classnames.txt;
    /// Börker, Hartmann, Amann &amp; Romero-Mujalli 2018, doi 10.1594/PANGAEA.884822). 0 is the grid's no data.
    /// </summary>
    public static class GumClass
    {
        public const byte None = 0, Ae = 1, Af = 2, Al = 3, Ap = 4, At = 5, Au = 6, Ca = 7, Cu = 8, Du = 9, Ea = 10, Ed = 11, El = 12, Er = 13, Eu = 14,
            Gf = 15, Gl = 16, Gm = 17, Gp = 18, Gt = 19, Gu = 20, Iy = 21, Lu = 22, Mu = 23, Op = 24, Ou = 25, Pg = 26, Pp = 27, Ps = 28, Pu = 29,
            Us = 30, Wl = 31, Wu = 32, Yb = 33, Yd = 34, Yl = 35, Ym = 36, Ys = 37, Yu = 38, Zu = 39;
    }
}
