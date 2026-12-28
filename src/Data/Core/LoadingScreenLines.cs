using System;

namespace EarthMap.Core
{
    /// <summary>
    /// (EA-0249) Earth's lines on the single-player loading screen. The game's screen (GuiScreenConnectingToServer, 1.22) shows
    /// the server's story-event and error lines, each after a time stamp, and stops updating for good once they hold more than
    /// <see cref="ScreenLimit"/> characters. Earth's lines take at most <see cref="Budget"/> of them, leaving the rest to the
    /// game's own lines and to errors. Progress lines stop at <see cref="Budget"/> less <see cref="Reserve"/>, the first one
    /// refused replaced by <see cref="FullLine"/>; the reserve keeps room for the lines that must be seen (a set's start, a retry,
    /// a failure, an end). Any thread.
    /// </summary>
    public sealed class LoadingScreenLines
    {
        public const int ScreenLimit = 10_000;
        public const int Budget = 6_000;
        public const int Reserve = 1_500;
        /// <summary>What the screen adds to each of Earth's lines: the time stamp and level ("10.12.2026 14:03:22 [StoryEvent] ",
        /// 33 at most), the mod logger's "[earth] " (8) and the line break.</summary>
        public const int Stamp = 42;
        public const string FullLine = "Earth: no more room on this screen for download progress. The downloads go on; their progress is in server-main.log (Open Logs folder).";

        readonly Action<string> show;
        readonly object gate = new();
        int used;
        bool full;

        public LoadingScreenLines(Action<string> show) => this.show = show;

        /// <summary>The characters Earth's lines have taken.</summary>
        public int Used { get { lock (gate) return used; } }

        /// <summary>Whether progress lines have stopped.</summary>
        public bool Full { get { lock (gate) return full; } }

        public static int Cost(string line) => line.Length + Stamp;

        /// <summary>Shows <paramref name="line"/> when it fits: a <paramref name="progress"/> line within the budget less the
        /// reserve, any other within the whole budget. False when it was not shown.</summary>
        public bool Say(string line, bool progress = false)
        {
            lock (gate)
            {
                if (progress && full) return false;
                if (progress && used + Cost(line) > Budget - Reserve)
                {
                    full = true;
                    Show(FullLine);
                    return false;
                }
                if (used + Cost(line) > Budget) return false;
                Show(line);
                return true;
            }
        }

        void Show(string line)
        {
            used += Cost(line);
            // (a screen closing as the line arrives can throw from the game's list; never a failed download)
            try { show(line); } catch (Exception) { }
        }
    }
}
