using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EarthMap.Core
{
    /// <summary>Downloads and verifies the pinned 30-arcsecond ground data sets into ModData/earth/ground.</summary>
    public static class GroundDownloader
    {
        public const string Release = "https://github.com/Temporal-Poets-Society/earth-ground/releases/download/egts-v1/";
        /// <summary>EarthParams.GroundData of a world made with these sets; 1 = a world made with the 2′ sets only.</summary>
        public const int SetsVersion = 2, TwoMinuteOnly = 1;
        public const string Subfolder = "ground";

        /// <summary>Release egts-v1 (README and manifest.json of Temporal-Poets-Society/earth-ground).</summary>
        public static readonly PinnedFile[] Sets =
        {
            new("global-soilgroup-30s.egts", 20_979_888, "b1b1f22d7c1d46a142a1ebdb86f802d4956213a4b26d61c033d0d214828089a8"),
            new("global-shangguan-30s.egts", 134_774_489, "d4c165f7b346aed9ba91f39778dda2f5c47962a857628dd81be8ee98282bc40d"),
            new("global-permafrost-30s.egts", 16_496_922, "ff9117624a5bdb6ce415832fd9634deeae1ce21ccaab2ed6dc0036dbae741739"),
        };

        /// <summary>Data version for the separate 30-arcsecond GLiM/Macrostrat rock set used by geology rules 4.</summary>
        public const int RockSetVersion = 1;
        public static readonly PinnedFile[] RockSets =
        {
            new("global-rock-30s-1.egts", 45_399_312, "725e75a74ad385fa0d7e1c16a0ab4ce33794b06be400ee4dbecb31741c1dcc98"),
        };

        public static long TotalBytes(IEnumerable<PinnedFile> sets = null) => (sets ?? Sets).Sum(s => s.Bytes);

        public static string PathOf(string dataFolder, PinnedFile s) => Path.Combine(dataFolder, Subfolder, s.Name);

        /// <summary>Lists absent or size-mismatched sets, optionally checking SHA-256 as well.</summary>
        public static List<PinnedFile> Missing(string dataFolder, bool hash, IEnumerable<PinnedFile> sets = null)
            => (sets ?? Sets).Where(s => !DataTransport.FileMatches(PathOf(dataFolder, s), s.Bytes, s.Sha256, hash)).ToList();

        /// <summary>
        /// Fetches every set that is missing or wrong from <paramref name="source"/> (a URL ending in '/' or a local folder)
        /// into <paramref name="dataFolder"/>/ground, blocking until done. True when every set is then present and checked.
        /// A file is written as name.part, resumed from where it broke (up to four tries each), checked and then moved into
        /// place, so a set is either whole or absent (DataTransport). Servers sharing the folder take turns
        /// (DataTransport.TakeTurnAsync).
        /// </summary>
        public static bool Ensure(string dataFolder, string source, Action<string> log, CancellationToken token = default, IEnumerable<PinnedFile> sets = null)
            => Get(dataFolder, source, log, token, sets) == Result.Here;

        public static async Task<bool> EnsureAsync(string dataFolder, string source, Action<string> log, CancellationToken token = default, IEnumerable<PinnedFile> sets = null)
            => await GetAsync(dataFolder, source, log, token, sets).ConfigureAwait(false) == Result.Here;

        /// <summary>
        /// How <see cref="Ensure"/> ended: Here, every set present and checked; Lacking, the source can't have them
        /// for good (none is set, or it answered that it doesn't have a set: HTTP 404, a folder without it), so a new world
        /// may decide for the 2′ sets; Failed, anything else (the network, a download that didn't check out, the disk), which
        /// may pass and must never become a world's choice for good.
        /// </summary>
        public enum Result { Here, Lacking, Failed }

        /// <summary><see cref="Ensure"/>, telling a source that lacks the sets from one that failed. <paramref name="screen"/>: the
        /// loading screen's lines (DataTransport.EnsureFilesAsync, EA-0249).</summary>
        public static Result Get(string dataFolder, string source, Action<string> log, CancellationToken token = default, IEnumerable<PinnedFile> sets = null,
            Action<string, bool> screen = null)
            => Task.Run(() => GetAsync(dataFolder, source, log, token, sets, screen), token).GetAwaiter().GetResult();

        public static async Task<Result> GetAsync(string dataFolder, string source, Action<string> log, CancellationToken token = default, IEnumerable<PinnedFile> sets = null,
            Action<string, bool> screen = null)
        {
            // The one protocol for a set of published files (DataTransport.EnsureFilesAsync); a set the source
            // doesn't have can't be had however long one waits: Lacking decides
            var specs = (sets ?? Sets).Select(s => new DataTransport.FileSpec(s.Name, PathOf(dataFolder, s), s.Bytes, s.Sha256)).ToList();
            var (result, _) = await DataTransport.EnsureFilesAsync(Path.Combine(dataFolder, Subfolder), specs, source, "GroundRepo", "ground source", "30″ ground set(s)", log, token,
                screen: screen).ConfigureAwait(false);
            return result switch { DataTransport.SetResult.Here => Result.Here, DataTransport.SetResult.Lacking => Result.Lacking, _ => Result.Failed };
        }
    }
}
