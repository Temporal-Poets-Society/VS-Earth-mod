using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EarthMap.Core
{
    /// <summary>The rock of each bridge that Earth's geology gives none (worlds on the game's own rock layers), kept in the
    /// savegame. It is read under whichever chunk of the bridge is made first, so a chunk made after a restart must not read it
    /// again (EA-0264).</summary>
    public sealed class BridgeRocks
    {
        public const string SaveKey = "earth-bridge-rocks";

        readonly Dictionary<(int X, int Z), string> rocks = new();
        readonly Action<byte[]> store;

        /// <param name="saved">What was stored before, or null.</param>
        /// <param name="store">Keeps the bytes with the world; called for each new bridge.</param>
        public BridgeRocks(byte[] saved, Action<byte[]> store)
        {
            this.store = store;
            if (saved == null) return;
            foreach (string line in Encoding.UTF8.GetString(saved).Split('\n'))
            {
                var part = line.Split(' ');
                if (part.Length == 3 && int.TryParse(part[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
                    && int.TryParse(part[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int z) && part[2].Length > 0) rocks[(x, z)] = part[2];
            }
        }

        /// <summary>The rock of the bridge with this first abutment: the one kept, else what is read now, which is then kept.</summary>
        public string Of(int anchorX, int anchorZ, Func<string> read)
        {
            lock (rocks)
            {
                if (rocks.TryGetValue((anchorX, anchorZ), out string rock)) return rock;
                rocks[(anchorX, anchorZ)] = rock = read();
                var text = new StringBuilder();
                foreach (var (at, r) in rocks) text.Append(at.X.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(at.Z.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(r).Append('\n');
                store(Encoding.UTF8.GetBytes(text.ToString()));
                return rock;
            }
        }
    }
}
