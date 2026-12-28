// SU-0013 phase 2: a game-free file after a move to a mechanic folder (src/<Mechanic>/Core/..., here src/Things/Core). The tool's coreSegment
// rule must count it as game-free (Core) although it is not under src/Core. Not part of Earth.
namespace Fx.Core
{
    public class Moved
    {
        public Plain2 First;
    }
}
