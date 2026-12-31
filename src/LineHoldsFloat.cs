using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace EarthMap
{
    /// <summary>
    /// HY-0075: the line holds a cast float in a current. The game's water carries a float off at about 1.2 blocks a second and its line snaps some
    /// 20 blocks from the fisher, after 14 to 22 s, while a bite takes 5 to 25 s; so rivers lost nearly every cast. Here the float drifts
    /// <see cref="Slack"/> from where it fell and stays. Only the sideways motion in flowing water is touched: bobbing, the dip of a bite, still water
    /// and a line that snaps because the fisher walks away stay the game's. Added to the game's float by assets/earth/patches/fishing-line.json.
    /// </summary>
    public sealed class LineHoldsFloat : EntityBehavior
    {
        public const string Name = "EarthLineHoldsFloat";
        /// <summary>Blocks the float drifts before the line is tight: enough to see the current pull, and far from the 20 at which the line snaps.</summary>
        public const double Slack = 1;
        /// <summary>The share of its way beyond the slack a held float goes back in a 60th of a second. The server runs up to a dozen steps of physics
        /// between two calls when it is late; at 0.05 the float still doesn't swing past its place then.</summary>
        const double Back = 0.05;

        double fellX, fellZ;
        bool fell;
        readonly BlockPos at = new(0);

        public LineHoldsFloat(Entity entity) : base(entity) { }
        public override string PropertyName() => Name;

        /// <summary>So the game calls it right before the float's own physics, on that thread, and also while the float swims (EntityBobber leaves its
        /// other behaviours out then). It reads one block, as the physics does, and changes this float only.</summary>
        public override bool ThreadSafe => true;

        public override void OnGameTick(float deltaTime)
        {
            if (entity.World.Side != EnumAppSide.Server || !entity.FeetInLiquid && !entity.Swimming) return;
            var pos = entity.Pos;
            if (!fell) { (fellX, fellZ, fell) = (pos.X, pos.Z, true); return; }
            at.Set(pos);
            if (entity.World.BlockAccessor.GetBlock(at, BlockLayersAccess.Fluid) is not IBlockFlowing { IsStill: false }) return;
            Hold(pos.X - fellX, pos.Z - fellZ, ref pos.Motion.X, ref pos.Motion.Z);
        }

        /// <summary>Beyond the slack the float no longer moves away from where it fell, and comes back to the end of the slack.</summary>
        internal static void Hold(double fromX, double fromZ, ref double motionX, ref double motionZ)
        {
            double far = Math.Sqrt(fromX * fromX + fromZ * fromZ);
            if (far <= Slack) return;
            double outX = fromX / far, outZ = fromZ / far, tooFast = motionX * outX + motionZ * outZ + (far - Slack) * Back;
            if (tooFast <= 0) return;
            motionX -= tooFast * outX;
            motionZ -= tooFast * outZ;
        }
    }

    public sealed class LineHoldsFloatSystem : ModSystem
    {
        public override void Start(ICoreAPI api) => api.RegisterEntityBehaviorClass(LineHoldsFloat.Name, typeof(LineHoldsFloat));

        /// <summary>After Earth's other systems, on which it does not depend.</summary>
        public override double ExecuteOrder() => 0.100008;
    }
}
