using Vintagestory.API.Common;

// The adapter half of Fx.Core.Mixed (src/Core/Fixtures.cs): it names the game and an adapter type.
namespace Fx.Core
{
    public partial class Mixed
    {
        public ICoreAPI Api;
        public Fx.Adapter Adapter;
    }
}

namespace Fx
{
    public class Adapter
    {
        public Core.FxModel Build(Core.FxParams p) => new Core.FxModel { ForestRules = p.ForestRules, GuardRules = p.GuardRules, PlainRules = p.PlainRules };
    }
}
