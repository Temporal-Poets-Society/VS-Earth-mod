using System;
using System.Globalization;
using EarthMap.Core;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent.Mechanics;

namespace EarthMap
{
    /// <summary>
    /// EarthWeather, the windmills' own reading of Earth's wind (EA-0428): vanilla's windmill rotor runs at full speed from 0.6
    /// of its wind, tuned for vanilla's wind; Earth's is the real 10 m wind at 25 m/s per unit, so a rotor would need a gale.
    /// Only the rotor's reading is scaled, by the world setting <see cref="WindmillWindKey"/>; every other reader of the wind
    /// keeps the real wind.
    /// </summary>
    public partial class EarthWeather
    {
        /// <summary>Whether the weather regions' wind is Earth's on this process (<see cref="RegionWindPostfix"/> went in): the
        /// rotor reads the regions, and only Earth's wind there is scaled.</summary>
        static volatile bool RegionWindPatched;

        /// <summary>The world setting (Earth tab, and /worldconfig on a running world): the real wind in m/s that turns a
        /// windmill at full speed, or <see cref="WindmillRealWind"/>. Not part of the world's saved Earth parameters.</summary>
        internal const string WindmillWindKey = "earthWindmillWind", WindmillRealWind = "real";

        // the Earth tab's choices; 7 m/s (an open coast or ridge) by default, so a calm inland day of 1-2 m/s still turns
        // slowly (the author, 21 December 2026: "it needs to be modifier in settings")
        internal static readonly double[] WindmillChoicesMps = { 3, 5, 7, 10 };
        internal const double WindmillDefaultMps = 7.0, WindmillFullSpeed = 0.6;

        /// <summary>The setting's real wind for full speed in m/s; 0 for real wind (no scaling); the default for no setting or
        /// a value that is not one of the choices.</summary>
        internal static double WindmillFullSpeedMps(string setting)
        {
            if (setting == null) return WindmillDefaultMps;
            if (setting.Trim().Equals(WindmillRealWind, StringComparison.OrdinalIgnoreCase)) return 0;
            return double.TryParse(setting, NumberStyles.Float, CultureInfo.InvariantCulture, out double mps) ? WindmillChoice(mps) : WindmillDefaultMps;
        }

        static double WindmillChoice(double mps) => Array.IndexOf(WindmillChoicesMps, mps) >= 0 ? mps : WindmillDefaultMps;

        /// <summary>The wind a windmill rotor turns by, from the wind vanilla's reader gives it in Earth's world (Earth's wind
        /// with vanilla's height bonus, in vanilla's unit): a straight line from calm, <paramref name="fullSpeedMps"/> giving
        /// vanilla's full speed 0.6, capped at vanilla's strongest wind.</summary>
        internal static double WindmillWind(double earthWind, double fullSpeedMps)
        {
            if (!(earthWind > 0)) return 0;
            double mps = earthWind * WeatherModel.MetersPerSecondPerUnit;
            return Math.Min(WindmillFullSpeed * mps / fullSpeedMps, WeatherModel.MaxStrength);
        }

        // (per side) the setting's text last read and the m/s it gave: the rotor asks every second, so it is parsed only when
        // the text changes (/worldconfig sets a new string)
        string windmillSettingSeen;
        double windmillSettingMps = WindmillDefaultMps;

        /// <summary>This side's world setting in m/s (0 = real wind), without allocating. Clients get the world config when
        /// they join; the rotor's speed is the server's (clients show the info line and sound by their own reading).</summary>
        double WindmillSetting(ITreeAttribute config)
        {
            switch (config?[WindmillWindKey])
            {
                case StringAttribute s:
                    if (!ReferenceEquals(s.value, windmillSettingSeen)) { windmillSettingMps = WindmillFullSpeedMps(s.value); windmillSettingSeen = s.value; }
                    return windmillSettingMps;
                case IntAttribute i: return WindmillChoice(i.value);
                case DoubleAttribute d: return WindmillChoice(d.value);
                default: return WindmillDefaultMps;
            }
        }

        /// <summary>After vanilla's rotor read its wind (BEBehaviorWindmillRotor.CheckWindSpeed, every second on both sides):
        /// the windmill's reading of Earth's wind in its place. Its own zero (no sunlight) stays zero.</summary>
        static void WindmillRotorPostfix(BEBehaviorWindmillRotor __instance, ref double ___windSpeed)
        {
            var api = __instance?.Api;
            var sys = api == null ? null : For(api.Side);
            if (sys?.Model == null || !sys.ControlsWind || !RegionWindPatched) return;
            double fullSpeedMps = sys.WindmillSetting(api.World?.Config);
            if (fullSpeedMps > 0) ___windSpeed = WindmillWind(___windSpeed, fullSpeedMps);
        }
    }
}
