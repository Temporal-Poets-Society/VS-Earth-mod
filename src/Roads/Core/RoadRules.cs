using System;
using System.Collections.Generic;
using System.Text.Json;

namespace EarthMap.Core
{
    public sealed class RoadRules
    {
        public const int Version = 5;
        public static string Asset(int rules) => "earth:config/roads-rules-v" + rules + ".json";

        public const byte None = 0;
        public const byte Paved = 1, Trodden = 2;
        public static readonly string[] SurfaceNames = { "none", "paved", "trodden" };

        public readonly struct Way
        {
            public readonly byte Surface;
            // In blocks.
            public readonly int Width;
            public Way(byte surface, int width) { Surface = surface; Width = surface == None ? 0 : width; }
        }

        public readonly int Rules;
        public readonly string[] Block = new string[3];
        public readonly string PavedSnow;
        /// <summary>Stair codes with {side} naming the higher side of the step, uphill.</summary>
        public readonly string PavedStairs, PavedStairsSnow;
        // Smooth and Flatten are in stations; Shoulder and SolidBelow are in blocks.
        public readonly int Smooth, Flatten, Shoulder, SolidBelow;
        // Maximum fill depth in blocks below a cave mouth.
        public readonly int CaveFill;
        // FordRun is stations per block of fall; FordMaxDrop is blocks above water.
        public readonly double FordRun;
        public readonly int FordMaxDrop;
        // Verge, PondsOff and StructuresOff are in blocks from the road's edge.
        public readonly double Verge;
        public readonly double PondsOff;
        public readonly double StructuresOff;
        // OffSpacing and OffShift are in blocks.
        public readonly double OffSpacing;
        public readonly int OffShift;
        // MaxChord, ShortLeg and MaxCut are blocks; SharpTurn is degrees; MaxGrade is blocks per block.
        public readonly double MaxChord, MinRatio, SharpTurn, ShortLeg, MaxGrade, MaxCut;
        // In blocks of water depth.
        public readonly int FordDepth;
        readonly Way[,] byKind = new Way[RoadData.Kinds.Length, RoadData.Ranks.Length];
        readonly Way?[,] byState = new Way?[RoadData.States.Length, RoadData.Ranks.Length];

        public RoadRules(string json, int rules)
        {
            Rules = rules;
            string file = "roads-rules-v" + rules + ".json";
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != rules) throw new FormatException(file + ": version " + root.GetProperty("version") + ", expected " + rules);
            var surfaces = root.GetProperty("surfaces");
            var paved = surfaces.GetProperty("paved");
            Block[Paved] = paved.GetProperty("block").GetString();
            PavedSnow = paved.GetProperty("snow").GetString();
            PavedStairs = paved.GetProperty("stairs").GetString();
            PavedStairsSnow = paved.GetProperty("stairsSnow").GetString();
            Block[Trodden] = surfaces.GetProperty("trodden").GetProperty("block").GetString();
            if (!PavedStairs.Contains("{side}") || !PavedStairsSnow.Contains("{side}")) throw new FormatException(file + ": the paved stairs need {side}");
            var profile = root.GetProperty("profile");
            Smooth = profile.GetProperty("smooth").GetInt32();
            Flatten = profile.GetProperty("flatten").GetInt32();
            Shoulder = profile.GetProperty("shoulder").GetInt32();
            SolidBelow = profile.GetProperty("solidBelow").GetInt32();
            CaveFill = profile.GetProperty("caveFill").GetInt32();
            FordRun = profile.GetProperty("fordRun").GetDouble();
            FordMaxDrop = profile.GetProperty("fordMaxDrop").GetInt32();
            Verge = root.GetProperty("verge").GetDouble();
            PondsOff = root.GetProperty("pondsOff").GetDouble();
            StructuresOff = root.GetProperty("structuresOff").GetDouble();
            if (StructuresOff < 0) throw new FormatException(file + ": structuresOff below 0");
            // Rules 3's fixes (EA-0235, EA-0290, EA-0264, EA-0291): earlier files lack the keys and keep their behaviour.
            bool three = rules >= RestoreRules;
            SpringsOff = three ? root.GetProperty("springsOff").GetDouble() : -1;
            if (three && SpringsOff < 0) throw new FormatException(file + ": springsOff below 0");
            var off = root.GetProperty("keepOffWater");
            OffSpacing = off.GetProperty("spacing").GetDouble();
            OffShift = off.GetProperty("shift").GetInt32();
            if (CaveFill < 0 || FordRun < 1 || FordMaxDrop < 0 || PondsOff < 0 || OffSpacing < 1 || OffShift < 0)
                throw new FormatException(file + ": bad caveFill, fordRun, fordMaxDrop, pondsOff or keepOffWater");
            var straighten = root.GetProperty("straighten");
            MaxChord = straighten.GetProperty("maxChord").GetDouble();
            MinRatio = straighten.GetProperty("minRatio").GetDouble();
            SharpTurn = straighten.GetProperty("sharpTurn").GetDouble();
            ShortLeg = straighten.GetProperty("shortLeg").GetDouble();
            MaxGrade = straighten.GetProperty("maxGrade").GetDouble();
            MaxCut = straighten.GetProperty("maxCut").GetDouble();
            if (Smooth < 0 || Flatten < 0 || Shoulder < 0 || Shoulder > 8 || SolidBelow < 0 || Verge < 0 || MaxChord < 0 || MinRatio <= 1
                || SharpTurn <= 0 || SharpTurn > 180 || ShortLeg < 0 || MaxGrade <= 0 || MaxCut < 0)
                throw new FormatException(file + ": bad profile, verge or straighten");
            var kinds = root.GetProperty("kinds");
            for (int k = 0; k < RoadData.Kinds.Length; k++)
            {
                if (!kinds.TryGetProperty(RoadData.Kinds[k], out var e)) throw new FormatException(file + ": no rule for the ground kind \"" + RoadData.Kinds[k] + "\"");
                for (int r = 0; r < RoadData.Ranks.Length; r++) byKind[k, r] = WayOf(e, r, file);
            }
            foreach (var s in root.GetProperty("states").EnumerateObject())
            {
                int state = Array.IndexOf(RoadData.States, s.Name);
                if (state < 0) throw new FormatException(file + ": no state \"" + s.Name + "\"");
                for (int r = 0; r < RoadData.Ranks.Length; r++) byState[state, r] = WayOf(s.Value, r, file);
            }
            FordDepth = root.GetProperty("fordDepth").GetInt32();
            if (FordDepth < 0) throw new FormatException(file + ": fordDepth below 0");
            var br = root.GetProperty("bridges");
            foreach (var k in br.GetProperty("kinds").EnumerateArray())
            {
                int kind = Array.IndexOf(RoadData.CrossingKinds, k.GetString());
                if (kind < 0) throw new FormatException(file + ": no crossing kind \"" + k.GetString() + "\"");
                bridgeKinds[kind] = true;
            }
            var blocks = br.GetProperty("blocks");
            BridgeBlock = blocks.GetProperty("full").GetString();
            BridgeStairs = blocks.GetProperty("stairs").GetString();
            BridgeSlab = blocks.GetProperty("slab").GetString();
            var subs = new Dictionary<string, string>();
            foreach (var s in br.GetProperty("substitutes").EnumerateObject()) subs[s.Name] = s.Value.GetString();
            RockSubstitutes = subs;
            FallbackRock = br.GetProperty("fallbackRock").GetString();
            BridgeMaxSpan = br.GetProperty("maxSpan").GetInt32();
            BridgeClearance = br.GetProperty("clearance").GetInt32();
            BridgeMaxArch = br.GetProperty("maxArch").GetInt32();
            BridgeMinWidth = br.GetProperty("minWidth").GetInt32();
            BridgeArchRise = br.GetProperty("archRise").GetDouble();
            var ap = br.GetProperty("approach");
            ApproachRun = ap.GetProperty("run").GetDouble();
            SteepestRun = ap.GetProperty("steepestRun").GetDouble();
            ApproachLengths = ap.GetProperty("bridgeLengths").GetInt32();
            MaxApproach = ap.GetProperty("max").GetInt32();
            RestoresBridges = three && br.GetProperty("restore").GetBoolean();
            ColumnRock = !three || br.GetProperty("columnRock").GetBoolean();
            RampUntilClear = three && ap.GetProperty("untilClear").GetBoolean();
            if (!BridgeBlock.Contains("{rock}") || !BridgeStairs.Contains("{rock}") || !BridgeStairs.Contains("{side}") || !BridgeSlab.Contains("{rock}")
                || !BridgeSlab.Contains("{half}") || BridgeMaxSpan < 3 || BridgeClearance < 0 || BridgeMaxArch < 1 || BridgeMinWidth < 1 || BridgeMinWidth > 9 || BridgeArchRise < 0.5
                || SteepestRun < 2 || ApproachRun < SteepestRun || ApproachLengths < 1 || MaxApproach < 8)
                throw new FormatException(file + ": bad bridges");
        }

        readonly bool[] bridgeKinds = new bool[RoadData.CrossingKinds.Length];
        /// <summary>Bridge patterns: stair {side} is the lower side; slab {half} is down for decks and up for arches.</summary>
        public readonly string BridgeBlock, BridgeStairs, BridgeSlab, FallbackRock;
        public readonly IReadOnlyDictionary<string, string> RockSubstitutes;
        // Span, clearance and deck width are in blocks; arch width is in stations.
        public readonly int BridgeMaxSpan, BridgeClearance, BridgeMaxArch, BridgeMinWidth;
        // Rise is in blocks; wider arches flatten so the deck need not rise.
        public readonly double BridgeArchRise;
        // Stations per block of fall; a run of 2 permits walking without jumping.
        public readonly double ApproachRun, SteepestRun;
        // ApproachLengths is in bridge lengths; MaxApproach is in blocks.
        public readonly int ApproachLengths, MaxApproach;

        /// <summary>The first rules with <see cref="SpringsOff"/>, <see cref="RestoresBridges"/>, <see cref="ColumnRock"/> off and
        /// <see cref="RampUntilClear"/>.</summary>
        public const int RestoreRules = 3;
        /// <summary>The first rules whose bridges are straight from end to end, the roads led to them (BridgePlans).</summary>
        public const int StraightRules = 4;
        /// <summary>The first rules where a road keeps the points other roads end on, so that they meet it (EA-0356).</summary>
        public const int JoinRules = 5;
        /// <summary>Blocks from a road's edge to a hot spring's pool; below 0 springs are not kept off.</summary>
        public double SpringsOff { get; }
        /// <summary>Bridge blocks are put back where later passes wrote soil, gravel or sand over them.</summary>
        public bool RestoresBridges { get; }
        /// <summary>Without a geology rock a bridge takes the first rock under the column of the chunk that asks first.</summary>
        public bool ColumnRock { get; }
        /// <summary>A ramp is worked out until it clears all the water it covers, not for a fixed number of passes.</summary>
        public bool RampUntilClear { get; }

        public static string BridgeCode(string pattern, string rock, string sideOrHalf = null)
            => pattern.Replace("{rock}", rock).Replace("{side}", sideOrHalf ?? "").Replace("{half}", sideOrHalf ?? "");

        /// <summary>Whether the recorded crossing kind gets a stone bridge.</summary>
        public bool Bridges(byte kind) => kind < bridgeKinds.Length && bridgeKinds[kind];

        static Way WayOf(JsonElement e, int rank, string file)
        {
            string s = e.GetProperty("surface").GetString();
            byte surface = (byte)Array.IndexOf(SurfaceNames, s);
            if (surface > Trodden) throw new FormatException(file + ": no surface \"" + s + "\"");
            if (surface == None) return new Way(None, 0);
            var w = e.GetProperty("width");
            int width = w.ValueKind == JsonValueKind.Array ? w[rank].GetInt32() : w.GetInt32();
            if (width < 1 || width > 9) throw new FormatException(file + ": a width of " + width + " blocks");
            return new Way(surface, width);
        }

        /// <summary>Surface and width for a road, including state overrides.</summary>
        public Way For(RoadData.Road road) => byState[road.State, road.Rank] ?? byKind[road.Kind, road.Rank];

        public string Describe()
        {
            var parts = new List<string>();
            for (int k = 0; k < RoadData.Kinds.Length; k++)
            {
                var main = byKind[k, 0];
                parts.Add(RoadData.Kinds[k] + " " + (main.Surface == None ? "not laid" : SurfaceNames[main.Surface] + " " + byKind[k, 0].Width + "/" + byKind[k, 1].Width + "/" + byKind[k, 2].Width));
            }
            var kinds = new List<string>();
            for (int k = 0; k < bridgeKinds.Length; k++) if (bridgeKinds[k]) kinds.Add(RoadData.CrossingKinds[k]);
            return string.Join(", ", parts) + " blocks (main/secondary/local); level across, stepped with stairs, rises and dips under " + Flatten
                + " blocks flattened, banks shaped " + Shoulder + " columns out, no trees within " + Verge + " blocks, knots under " + MaxChord
                + " blocks straightened; fords up to " + FordDepth + " block" + (FordDepth == 1 ? "" : "s") + " deep; stone bridges ("
                + BridgeBlock + ") at recorded crossings of the kinds " + (kinds.Count > 0 ? string.Join(", ", kinds) : "none") + ", spans up to " + BridgeMaxSpan
                + " blocks, decks at least " + BridgeMinWidth + " wide, arches up to " + BridgeMaxArch + " rising up to " + BridgeArchRise + ", " + BridgeClearance + " blocks clear over the water, approaches a block in " + ApproachRun
                + " (up to " + ApproachLengths + " bridge lengths, else down to a block in " + SteepestRun + ")"
                + (Rules >= RestoreRules ? "; no hot spring within " + SpringsOff + " blocks, bridge blocks put back over deposits and ash, "
                    + (ColumnRock ? "" : FallbackRock + " where the geology gives no rock, ") + "ramps clear of all water under them" : "");
        }
    }
}
