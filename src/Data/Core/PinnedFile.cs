using System;
using System.Security.Cryptography;

namespace EarthMap.Core
{
    /// <summary>
    /// A published file as this Earth pins it: its name in the release, its size and SHA-256 (lower or upper case hex). A
    /// changed file goes up under a new name, so a pin never changes meaning. The owners keep their own pins (the data
    /// store, the road files, the ground sets, the monthly temperatures, the GLO-90 manifest and its tiles).
    /// </summary>
    public sealed record PinnedFile(string Name, long Bytes, string Sha256)
    {
        /// <summary>Whether <paramref name="data"/> is this file: its size and SHA-256.</summary>
        public bool Matches(ReadOnlySpan<byte> data) => data.Length == Bytes && HashIs(SHA256.HashData(data), Sha256);

        /// <summary>Whether <paramref name="data"/> is this file, and if not why (missing, its size or its SHA-256).</summary>
        public bool Matches(byte[] data, out string why)
        {
            why = null;
            if (data == null) why = "missing";
            else if (data.Length != Bytes) why = $"{data.Length:N0} bytes, not {Bytes:N0}";
            else
            {
                byte[] hash = SHA256.HashData(data);
                if (!HashIs(hash, Sha256)) why = "SHA-256 " + Convert.ToHexString(hash).ToLowerInvariant() + ", not " + Sha256;
            }
            return why == null;
        }

        /// <summary>Whether a file's SHA-256 is <paramref name="sha256"/> (hex, either case; null matches nothing).</summary>
        public static bool HashIs(ReadOnlySpan<byte> hash, string sha256)
            => sha256 != null && Convert.ToHexString(hash).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }
}
