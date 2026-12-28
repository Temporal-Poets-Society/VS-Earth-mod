using InnerAlias = Fx.Core.Outer.Inner;

// SU-0013 phase 2, gate G3: constructs for the qualifier rule, the constants count and a cycle across folders
// (tests/DepGraphTests names each). Not part of Earth.
namespace Fx.Core
{
    /// <summary>Names the nested type through its outer type: an edge to Inner only.</summary>
    public class Spelled { public Outer.Inner Field; }

    /// <summary>The same through a file-level alias: the same edges.</summary>
    public class Aliased { public InnerAlias Field; }

    /// <summary>Reads only constants of FxConsts (src/Things/Core/Consts.cs).</summary>
    public class ConstUser { public int Value = FxConsts.Seven + FxConsts.Eight; }

    /// <summary>Left (placed in src/Things) and Right (placed in src/Other): one layer, a cycle across two folders.</summary>
    public class Left { public Right Next; }
    public class Right { public Left Back; }
}
