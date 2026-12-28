using System;

namespace EarthMap.Core
{
    /// <summary>A bridge of roads rules 4 on one line of the grid: ramp, abutment, deck on its arches, abutment, ramp.</summary>
    static class StraightBridge
    {
        // Blocks of road straight on past each foot, so that nobody turns on the ramp itself: a cart's length.
        public const int Landing = 4;
        // Blocks the ground may rise or fall at once where road and ramp meet, or stand over the deck; the road cuts or fills
        // that much unseen.
        const int SteepestFoot = 2;

        /// <summary>The ground a bridge's column stands on: under a straight bridge's road it is dug out where it stands as high as
        /// the road, so that the road keeps its width through a bank. Bridges of older rules leave it.</summary>
        public static int DugTo(RoadBridges.Bridge b, int k, bool outer, int ground, bool wet)
            => b.Straight && !outer && !wet ? Math.Min(ground, RoadBridges.TopBlock(b.Surface[k], out _) - 1) : ground;

        /// <summary>The bridge over the water from lo to hi along an axis, or null with the reason. line is the block across
        /// the axis its middle column stands on, or for an even width the block right of its middle edge; run is the ramps'
        /// blocks for a block of fall.</summary>
        public static RoadBridges.Bridge Build(PlanWindow w, RoadRules rules, bool alongX, int line, int lo, int hi, int width, double run, out string refused)
        {
            int full = width + 2, low = line - full / 2;
            (int Top, int WaterTop) At(int along, int across) => alongX ? w.At(along, across) : w.At(across, along);
            int Top(int along) => At(along, line).Top;
            // the highest water under the full width, its deepest in the same columns; -1 on dry ground
            int Water(int along, out int depth)
            {
                int level = -1;
                depth = 0;
                for (int k = 0; k < full; k++)
                {
                    var c = At(along, low + k);
                    if (c.WaterTop <= c.Top) continue;
                    level = Math.Max(level, c.WaterTop);
                    depth = Math.Max(depth, c.WaterTop - c.Top);
                }
                return level;
            }

            int level = -1;
            for (int i = lo; i <= hi; i++) level = Math.Max(level, Water(i, out _));
            AbutmentsOnShallows(rules, ref lo, ref hi, i => { Water(i, out int d); return d <= RoadBridges.EdgeDepth; });
            int river = hi - lo + 1;
            var arches = RoadBridges.PlanArches(river, rules.BridgeMaxArch);
            double rise = RoadBridges.ArchRise(river, rules.BridgeMaxArch, rules.BridgeArchRise) / 2.0;
            var parts = new RoadBridges.Part[river];
            var soffit = new int[river];
            var shape = new RoadBridges.Soffit[river];
            int at = 0;
            for (int a = 0; a < arches.Length; a++)
            {
                RoadBridges.ArchSoffit(arches[a], rise, soffit, shape, at);
                for (int c = 0; c < arches[a]; c++) parts[at + c] = RoadBridges.Part.Arch;
                at += arches[a];
                if (a < arches.Length - 1) parts[at++] = RoadBridges.Part.Pier;
            }
            int lowest = int.MaxValue, highest = int.MinValue;
            for (int i = 0; i < river; i++)
                if (parts[i] == RoadBridges.Part.Arch) { lowest = Math.Min(lowest, soffit[i]); highest = Math.Max(highest, soffit[i]); }
            int spring = level + 1 + rules.BridgeClearance - lowest, deck = spring + highest + 1;
            // a bank over the deck lifts it
            int bank = Math.Min(Top(lo - 1), Top(hi + 1));
            if (bank > deck) { spring += bank - deck; deck = bank; }
            for (int i = lo - 1; i <= hi + 1; i++)
                if (Top(i) - deck > SteepestFoot) { refused = "a bank too high for the deck"; return null; }

            int surface = RoadBridges.SurfaceOf(deck, false);
            int before = Ramp(lo - 1, -1, out refused);
            int after = before < 0 ? -1 : Ramp(hi + 1, +1, out refused);
            if (after < 0) return null;
            // only the steepest ramps may run on for more than the rules' bridge lengths
            if (run > rules.SteepestRun && Math.Max(before, after) > rules.ApproachLengths * (river + 2)) { refused = "the ramps are too long"; return null; }

            int first = lo - 1 - before, span = after + hi + 1 - first + 1;
            var b = new RoadBridges.Bridge
            {
                Straight = true, Width = width, First = first, Lo = lo - first, Hi = hi - first, Level = level, Spring = spring, Deck = deck, Arches = arches,
                RunBefore = run, RunAfter = run, ApproachBefore = before, ApproachAfter = after, GridLo = 0, GridHi = span - 1,
                Surface = new int[span], Ground = new int[span], Water = new bool[span], Parapet = new bool[span], Parts = new RoadBridges.Part[span],
                SoffitY = new int[span], SoffitShape = new RoadBridges.Soffit[span],
                UX = alongX ? 1 : 0, UZ = alongX ? 0 : 1,
            };
            // a station is the block of that number along the axis
            double across = width % 2 == 1 ? line + 0.5 : line;
            b.X0 = alongX ? 0.5 : across;
            b.Z0 = alongX ? across : 0.5;
            for (int k = 0; k < span; k++)
            {
                int i = first + k, top = Top(i), over = i < lo - 1 ? lo - 1 - i : i > hi + 1 ? i - hi - 1 : 0;
                b.Ground[k] = top;
                b.Water[k] = At(i, line).WaterTop > top;
                b.SoffitY[k] = -1;
                b.Surface[k] = RoadBridges.Fall(surface, over, run);
                b.Parts[k] = over > 0 ? RoadBridges.Part.Approach : i == lo - 1 || i == hi + 1 ? RoadBridges.Part.Abutment : parts[i - lo];
                b.Parapet[k] = over == 0 || b.Surface[k] - RoadBridges.SurfaceOf(top, false) >= RoadBridges.ApproachParapetHalfBlocks;
                if (b.Parts[k] != RoadBridges.Part.Arch) continue;
                b.SoffitY[k] = spring + soffit[i - lo];
                b.SoffitShape[k] = shape[i - lo];
            }
            RoadBridges.CloseParapetGaps(b);
            double from = first - 0.5, to = first + span - 0.5, side = RoadCourses.Reach(width, 1, 1) + 2;
            b.LA = new[] { from, to };
            b.LX = new[] { b.X0 + b.UX * from, b.X0 + b.UX * to };
            b.LZ = new[] { b.Z0 + b.UZ * from, b.Z0 + b.UZ * to };
            b.MinX = b.LX[0] - side; b.MaxX = b.LX[1] + side;
            b.MinZ = b.LZ[0] - side; b.MaxZ = b.LZ[1] + side;
            b.AnchorX = alongX ? lo - 1 : line;
            b.AnchorZ = alongX ? line : lo - 1;
            b.AnchorTop = Top(lo - 1);
            return b;

            // the ramp's length from an abutment, -1 where it finds no dry, walkable foot
            int Ramp(int abutment, int dir, out string why)
            {
                why = "";
                for (int j = 1; j <= rules.MaxApproach; j++)
                {
                    int i = abutment + dir * j, ramp = RoadBridges.Fall(surface, j, run);
                    if (Water(i, out _) >= 0) { why = "water under a ramp"; return -1; }
                    if (RoadBridges.SurfaceOf(Top(i), false) < ramp) continue;
                    if (Top(i) - RoadBridges.TopBlock(ramp, out _) > SteepestFoot) { why = "a bank too steep for a ramp"; return -1; }
                    for (int l = 0; l <= Landing; l++)
                    {
                        int q = i + dir * l;
                        if (Water(q, out _) >= 0) { why = "water at a foot"; return -1; }
                        if (Math.Abs(Top(q + dir) - Top(q)) > SteepestFoot || Math.Abs(Top(q + dir) - Top(i)) > l + SteepestFoot) { why = "steep ground at a foot"; return -1; }
                    }
                    return j - 1;
                }
                why = "a ramp never meets the ground";
                return -1;
            }
        }

        // An abutment may stand a block out on a shallow edge where that spares a pier.
        static void AbutmentsOnShallows(RoadRules rules, ref int lo, ref int hi, Func<int, bool> shallow)
        {
            int river = hi - lo + 1, arches = RoadBridges.PlanArches(river, rules.BridgeMaxArch).Length;
            if (arches == 1 || river <= 2) return;
            bool atLo = shallow(lo), atHi = shallow(hi);
            if (RoadBridges.PlanArches(river - 1, rules.BridgeMaxArch).Length < arches && (atLo || atHi)) { if (atLo) lo++; else hi--; }
            else if (RoadBridges.PlanArches(river - 2, rules.BridgeMaxArch).Length < arches && atLo && atHi) { lo++; hi--; }
        }
    }
}
