using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    /// <summary>
    /// Natural ranges of vanilla's land animals (assets/earth/config/fauna-vanilla.json, tools/build-vanilla-fauna.py,
    /// decision 0031): each animal type (entity code family and type, e.g. bear-polar, hyena-spotted) has the PHYLACINE
    /// present-natural range of the species it depicts, chickens a box over the red junglefowl's, butterflies every region
    /// but Antarctica ("excludedRegions", read through the region index). Types it doesn't list (other mods' animals) are
    /// not limited, nor are ranges given as regions when no region index is given.
    /// <para>Each entry may also carry "minWarmMonth" (°C): the animal lives only where the warmest month at the spawn's real
    /// elevation is at least this (real-altitude worlds, decision 0031): 6 °C, the tree line, for forest and lowland
    /// animals; 0.5 °C, the snow line, for those of alpine meadows and fell-fields; none for goats. Ranges and these limits
    /// replace the old "no land animals south of 60°S" guard (ranges proposal, step 2).</para>
    /// <para>An entry with a "climate" and a "habitat" (file version 4, EA-0346) is an animal whose whereabouts Earth decides alone:
    /// the yearly mean temperature and rain, at the ground, found over its 1318 range, and the country it keeps to
    /// (<see cref="AnimalHabitat"/>). They stand in for the game's own climate, height and forest limits, and
    /// <see cref="AnimalTerritories"/> shares the land among those kinds. Chickens and butterflies have neither. With the species'
    /// ranges (decision 0124, 1318 only) such an animal's part of the world and climate come from them instead, as a share.</para>
    /// <para>Given the region index, worlds placed as around 1318 (decision 0054) use each entry's 1318 range instead: the
    /// natural range without the regions the species had lost by then, and for domestic animals, which went feral when people
    /// disappeared, the regions where people kept them ("range1318Regions", replacing the natural range) or kept them beyond it
    /// ("added1318Regions"). The losses never remove an entry's current range ("currentMask", PHYLACINE current).</para>
    /// <para>Decision 0054's "Chickens everywhere" replaces the chicken's range (natural and 1318) with every region but its
    /// "everywhereExcludedRegions": everywhere people could keep them, not Antarctica.</para>
    /// </summary>
    public sealed class VanillaFaunaRanges
    {
        /// <summary>2: 1318 ranges (decision 0054); the tur ("goat-turdag") takes the East Caucasian tur's range. 3: altitude
        /// limits as data ("minWarmMonth") and a butterfly range ("excludedRegions"); no latitude guard.</summary>
        public const int Version = 3;
        /// <summary>The file's own format; 4: climate and habitat. Not saved with a world: where animals spawn may change in
        /// worlds already made (decision 0002), so <see cref="Version"/> stays.</summary>
        public const int FileVersion = 4;

        sealed class Entry : IAnimalRange
        {
            public string Key;
            /// <summary>Its species' key in the range file; null without a species.</summary>
            public string RangeKey;
            /// <summary>Its natural regions and climate; null: the raster or list here and its climate limits.</summary>
            public SpeciesRange Living { get; internal set; }
            public byte[] Mask, Current;
            public GeoBox[] Boxes;
            /// <summary>Natural range: every region but these.</summary>
            public RegionSet Excluded;
            /// <summary>Not limited by range (a range given as regions without a region index); the altitude limit still applies.</summary>
            public bool Unlimited;
            public double MinWarmMonth = double.NaN;
            /// <summary>Lowest and highest yearly mean temperature (°C) and rain (0..255) at the ground.</summary>
            public double MinTemp = double.NegativeInfinity, MaxTemp = double.PositiveInfinity, MinRain = double.NegativeInfinity, MaxRain = double.PositiveInfinity;
            /// <summary>Null: not an animal whose whereabouts Earth decides alone.</summary>
            public AnimalHabitat? Habitat;
            /// <summary>Animals in a pack, fewest and most; null: the game's herd.</summary>
            public (int Least, int Most)? Pack;
            public RegionSet Range1318, Added1318, Lost1318;
            public GeoBox[] LostBoxes1318;
            /// <summary>Whether anything of 1318 changes its natural range (read only in worlds placed as around then).</summary>
            public bool Has1318 => Range1318 != null || Added1318 != null || Lost1318 != null || LostBoxes1318 != null;

            public bool InRange(double lat, double lon, int region)
            {
                bool inRange = Range1318 != null ? Contains(Range1318, region)
                    : Natural(lat, lon, region) || Added1318 != null && Contains(Added1318, region);
                if (!inRange) return false;
                bool lost = Lost1318 != null && Contains(Lost1318, region) || LostBoxes1318 != null && GeoBox.Any(LostBoxes1318, lat, lon);
                return !lost || Current != null && RegionalFaunaCatalog.InMask(Current, lat, lon);
            }

            bool Natural(double lat, double lon, int region)
                => Mask != null ? RegionalFaunaCatalog.InMask(Mask, lat, lon)
                : Boxes != null ? GeoBox.Any(Boxes, lat, lon)
                : !Contains(Excluded, region);

            static bool Contains(RegionSet list, int region) => RegionRange.Contains(list, region);

            public double Country(in AnimalPlace place, SpeciesRange range, out RangeLimit limit)
            {
                limit = RangeLimit.SummerTooCool;
                if (RegionRange.TooCold(MinWarmMonth, place.Warm)) return 0;
                if (range != null && place.Living is { } living)
                    return range.Suits(living, place.Lapse, 0, !living.Known && InRange(place.Lat, place.Lon, place.Region), out limit);
                limit = !(place.Mean >= MinTemp) ? RangeLimit.YearTooCold : !(place.Mean <= MaxTemp) ? RangeLimit.YearTooHot
                    : !(place.Rain >= MinRain) ? RangeLimit.TooDry : !(place.Rain <= MaxRain) ? RangeLimit.TooWet
                    : InRange(place.Lat, place.Lon, place.Region) ? RangeLimit.None : RangeLimit.Elsewhere;
                return limit == RangeLimit.None ? 1 : 0;
            }

            public bool Offers(in AnimalPlace place) => Habitat is { } habitat && place.Offers(habitat);
        }

        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        readonly BotanicalRegions regions;
        readonly bool use1318;
        /// <summary>The listed animal types ("bear-polar", "chicken", ...), for /earth where.</summary>
        public IEnumerable<string> Keys => entries.Keys;
        /// <summary>The key in the range file of a listed animal type's species.</summary>
        public string RangeKeyOf(string key) => entries[key].RangeKey;
        /// <summary>Number of animal types limited by a range.</summary>
        public int Count { get; }
        /// <summary>Whether the 1318 ranges are in effect (a region index was given, and the world is placed as around 1318).</summary>
        public bool Uses1318 => regions != null && use1318;

        /// <param name="regions">The WGSRPD level-3 index (treeregions.json, shared); needed for region-based ranges and 1318.</param>
        /// <param name="chickensEverywhere">Decision 0054's world option: chickens are not limited by range (climate only), so
        /// every region has feathers for arrows.</param>
        /// <param name="use1318">With regions: the 1318 ranges (decision 0054) instead of the natural ones.</param>
        /// <param name="living">The species' ranges, as around 1318; read only with those.</param>
        public VanillaFaunaRanges(string json, BotanicalRegions regions = null, bool chickensEverywhere = false, bool use1318 = true, SpeciesRanges living = null)
        {
            this.regions = regions;
            this.use1318 = use1318;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != FileVersion) throw new FormatException("fauna-vanilla.json: unsupported version");
            foreach (var e in root.GetProperty("entries").EnumerateArray())
            {
                string key = e.GetProperty("family").GetString();
                if (e.TryGetProperty("type", out var t)) key += "-" + t.GetString();
                var entry = new Entry { Key = key, RangeKey = e.TryGetProperty("species", out var species) ? RegionalFaunaCatalog.AnimalKey + species.GetString() : null };
                entry.MinWarmMonth = RegionRange.MinWarmMonth(e);
                if (e.TryGetProperty("climate", out var climate) && e.TryGetProperty("habitat", out var habitat))
                {
                    (entry.MinTemp, entry.MaxTemp) = Limits(climate, "temp", key);
                    (entry.MinRain, entry.MaxRain) = Limits(climate, "rain", key);
                    entry.Habitat = Enum.TryParse<AnimalHabitat>(habitat.GetString(), ignoreCase: true, out var h) ? h
                        : throw new FormatException("fauna-vanilla.json: " + key + " has an unknown habitat");
                    if (Uses1318) entry.Living = living?.Find(entry.RangeKey);
                    if (e.TryGetProperty("pack", out var pack))
                        entry.Pack = (pack[0].GetInt32(), pack[1].GetInt32()) is var (least, most) && least >= 1 && most >= least ? (least, most)
                            : throw new FormatException("fauna-vanilla.json: " + key + " has a bad pack");
                }
                bool everywhere = chickensEverywhere && key == "chicken";
                if (everywhere) ExcludedRange(e, "everywhereExcludedRegions", entry, key);
                else if (e.TryGetProperty("mask", out var m))
                {
                    entry.Mask = Convert.FromBase64String(m.GetString());
                    if (entry.Mask.Length != RegionalFaunaCatalog.MaskBytes) throw new FormatException("fauna-vanilla.json: " + key + " has a bad range raster");
                }
                else if (e.TryGetProperty("envelopes", out var env)) entry.Boxes = Boxes(env, key);
                else if (e.TryGetProperty("excludedRegions", out _)) ExcludedRange(e, "excludedRegions", entry, key);
                else throw new FormatException("fauna-vanilla.json: " + key + " has no range");
                if (Uses1318 && !everywhere)
                {
                    entry.Range1318 = Regions(e, "range1318Regions", key);
                    entry.Added1318 = Regions(e, "added1318Regions", key);
                    entry.Lost1318 = Regions(e, "lost1318Regions", key);
                    if (e.TryGetProperty("lost1318Envelopes", out var lost)) entry.LostBoxes1318 = Boxes(lost, key);
                    if (e.TryGetProperty("currentMask", out var cm))
                    {
                        entry.Current = Convert.FromBase64String(cm.GetString());
                        if (entry.Current.Length != RegionalFaunaCatalog.MaskBytes) throw new FormatException("fauna-vanilla.json: " + key + " has a bad current raster");
                    }
                }
                entries[key] = entry;
                if (!entry.Unlimited) Count++;
            }
        }

        static (double, double) Limits(JsonElement climate, string property, string key)
        {
            var pair = climate.GetProperty(property);
            double low = pair[0].GetDouble(), high = pair[1].GetDouble();
            return low < high ? (low, high) : throw new FormatException("fauna-vanilla.json: " + key + " has bad climate limits");
        }

        void ExcludedRange(JsonElement e, string property, Entry entry, string key)
        {
            if (!e.TryGetProperty(property, out _)) throw new FormatException("fauna-vanilla.json: " + key + " has no " + property);
            if (regions != null) entry.Excluded = Regions(e, property, key);
            else entry.Unlimited = true;
        }

        static GeoBox[] Boxes(JsonElement list, string key)
        {
            var boxes = new List<GeoBox>();
            foreach (var b in list.EnumerateArray())
            {
                var values = new List<double>();
                foreach (var v in b.EnumerateArray()) values.Add(v.GetDouble());
                if (!GeoBox.TryFrom(values.ToArray(), out var box)) throw new FormatException("fauna-vanilla.json: " + key + " has a bad box");
                boxes.Add(box);
            }
            return boxes.ToArray();
        }

        RegionSet Regions(JsonElement e, string property, string key) => RegionRange.Regions(e, property, regions, "fauna-vanilla.json: " + key);

        // Entity code paths are few and long-lived; caching their entry keeps the spawn checks free of substring allocations.
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, Entry> byPath = new System.Collections.Concurrent.ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);

        Entry Find(string path) => byPath.TryGetValue(path, out var e) ? e : byPath.GetOrAdd(path, Resolve(path));

        Entry Resolve(string path)
        {
            int a = path.IndexOf('-');
            string family = a < 0 ? path : path.Substring(0, a);
            if (entries.TryGetValue(family, out var e)) return e;
            if (a < 0) return null;
            int b = path.IndexOf('-', a + 1);
            return entries.TryGetValue(b < 0 ? path : path.Substring(0, b), out e) ? e : null;
        }

        /// <summary>The region the ranges read at a place (land animals: every land point has one); -1 without the index.</summary>
        public int RegionAt(double lat, double lon) => regions?.FindLand(lat, lon) ?? -1;

        /// <summary>Whether a vanilla animal (entity code path such as "bear-polar-adult-male") may live at a place; true for
        /// animals without a range here.</summary>
        public bool Allows(string path, double lat, double lon)
            => !(Find(path) is { Unlimited: false } e) || e.InRange(lat, lon, e.Has1318 || e.Excluded != null ? RegionAt(lat, lon) : -1);
        /// <summary>The same at a place whose region is known.</summary>
        public bool Allows(string path, in AnimalPlace place)
            => !(Find(path) is { Unlimited: false } e) || e.InRange(place.Lat, place.Lon, place.Region);

        /// <summary>The entry an animal (entity code path) belongs to ("bear-polar"); null without one.</summary>
        public string KeyOf(string path) => Find(path)?.Key;

        /// <summary>Whether Earth alone decides where this animal lives (its entry has a climate and a habitat).</summary>
        public bool Decides(string path) => Find(path)?.Habitat != null;

        /// <summary>Whether a place suits an animal whose whereabouts Earth decides: its country and its habitat.</summary>
        public bool Suits(string path, in AnimalPlace place) => RangeOf(path) is { } range && range.Offers(place) && range.Country(place) > 0;

        /// <summary>Where such an animal lives; null for one whose whereabouts Earth doesn't decide.</summary>
        public IAnimalRange RangeOf(string path) => Find(path) is { Habitat: not null } e ? e : null;

        /// <summary>How many of this animal keep together, fewest and most; null where the game's herd stays.</summary>
        public (int Least, int Most)? PackOf(string path) => Find(path)?.Pack;

        /// <summary>Whether a range limits this animal (entity code path); for the placement inventory (decision 0047).</summary>
        public bool Covers(string path) => Find(path) is { Unlimited: false };

        /// <summary>Lowest warmest-month mean (°C, at the spawn's real elevation) the animal lives at; NaN: no limit or not listed.</summary>
        public double MinWarmMonth(string path) => Find(path)?.MinWarmMonth ?? double.NaN;
    }
}
