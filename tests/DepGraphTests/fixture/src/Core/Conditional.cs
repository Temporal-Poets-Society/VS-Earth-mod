// SU-0013 phase 2, gate G3 round 3: conditional compilation, which DepGraph does not evaluate (it parses without
// symbols). The tool must report the #if and the #elif. Not part of Earth.
namespace Fx.Core
{
#if FIXTURE_NEVER
    public class OnlyWithSymbol { public Plain1 Hidden; }
#elif FIXTURE_OTHER
    public class OnlyWithOther { }
#endif
}
