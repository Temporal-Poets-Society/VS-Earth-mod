using System.Collections.Generic;
using ProtoBuf;

// A small source tree for tools/DepGraph's own checks (tests/DepGraphTests, the Codex review of claude/phase0-tools).
// Every construct here stands for a pattern the review found the tool mishandled; DepGraphTests names each.
// Not part of Earth: compiled only by the tool, from tests/DepGraphTests/fixture.

namespace Fx.Core
{
    /// <summary>The saved params (the fixture's EarthParams).</summary>
    [ProtoContract]
    public class FxParams
    {
        [ProtoMember(1)] public int ForestRules;
        [ProtoMember(2)] public int GuardRules;
        [ProtoMember(3)] public int PlainRules;
    }

    /// <summary>A facts class by declaration (fixture's RulesFacts).</summary>
    public static class FxFacts
    {
        public static bool OpenLand(int rules) => rules >= 1;
    }

    public class FxModel
    {
        public int ForestRules;
        public int GuardRules;
        public int PlainRules;
        public object OpenLand;

        // review finding 2, TerrainModel.Ecology.cs:56: one operand from the rules, one not
        bool OpenLandOn => FxFacts.OpenLand(ForestRules) && OpenLand != null;
        public int UsesOpenLandOn() => OpenLandOn ? 1 : 0;

        // finding 2, a boolean whose value depends on the rules only through control flow
        bool Guarded()
        {
            if (GuardRules >= 2) return true;
            return false;
        }
        public int UsesGuarded() => Guarded() ? 1 : 0;

        // second review, new finding 2: a guard inside a local function (here never called) or a lambda is not the
        // outer method's guard, so the outer return does not depend on GuardRules
        bool NotGuarded()
        {
            bool Local() { if (GuardRules > 0) return true; return false; }
            System.Func<bool> lambda = () => { if (GuardRules > 1) return true; return false; };
            return false;
        }
        public int UsesNotGuarded() => NotGuarded() ? 1 : 0;

        // the plain case the tool handled before: all operands from the rules
        bool Plain => PlainRules >= 3;
        public int UsesPlain() => Plain ? 1 : 0;

        // a private method nothing calls: reported unused
        int Unused() => PlainRules + 1;
    }

    // finding 5: a cycle between a type and its own nested type
    public class Outer
    {
        public Inner Child;
        public class Inner
        {
            public Outer Back;
        }
    }

    // finding 3: a partial class with one part in Core and one outside it (Fx/Mixed.cs) that uses the game
    public partial class Mixed
    {
        public int CoreSide;
    }

    public class Plain1 { public Plain2 Next; }
    public class Plain2 { public Plain1 Back; public Plain1 Again; }
}
