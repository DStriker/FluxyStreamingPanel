using System.Security.Cryptography;
using System.Text;

namespace Fluxy.Core.Portal.Utils
{
    /// <summary>
    /// Token minting, hashing and shape checks for the Stalker portal protocol.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A portal token is 32 CSPRNG bytes rendered as 64 lower-case hexadecimal characters; the
    /// handshake <c>random</c> is 16 CSPRNG bytes rendered as 32 lower-case hexadecimal characters.
    /// Redis and failure rows never see the plaintext token: only its SHA-256 hex digest is
    /// compared (constant time) and stored.
    /// </para>
    /// <para>
    /// Device identities are trimmed and hashed with the same SHA-256 hex helper so a bound hash
    /// and a later presented identity compare without ever storing the identity itself.
    /// </para>
    /// </remarks>
    public static class PortalTokens
    {
        /// <summary>Length in characters of every portal session token (64 lower-case hex).</summary>
        public const int TokenLength = 64;

        /// <summary>Length in characters of the handshake <c>random</c> value (32 lower-case hex).</summary>
        public const int RandomLength = 32;

        /// <summary>Generates a portal session token: 64 lower-case hexadecimal characters.</summary>
        public static string GenerateToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

        /// <summary>Generates the handshake <c>random</c> value: 32 lower-case hexadecimal characters.</summary>
        public static string GenerateRandom() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        /// <summary>Lower-case SHA-256 hex digest of a UTF-8 string.</summary>
        /// <param name="value">Value to hash.</param>
        public static string Hash(string value)
            => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        /// <summary>Whether a presented token has the shape of a minted token (64 hex characters).</summary>
        /// <param name="token">Value as presented, possibly null.</param>
        public static bool IsWellFormedToken(string? token)
        {
            if (token is null || token.Length != TokenLength)
            {
                return false;
            }

            foreach (var character in token)
            {
                if (!(character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F'))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Constant-time comparison of two hashes. Returns false when either value is null or the
        /// lengths differ; equal-length values are compared with <see cref="CryptographicOperations.FixedTimeEquals"/>.
        /// </summary>
        /// <param name="left">First hash, possibly null.</param>
        /// <param name="right">Second hash, possibly null.</param>
        public static bool HashEquals(string? left, string? right)
        {
            if (left is null || right is null)
            {
                return false;
            }

            var leftBytes = Encoding.UTF8.GetBytes(left);
            var rightBytes = Encoding.UTF8.GetBytes(right);

            if (leftBytes.Length != rightBytes.Length)
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
        }

        /// <summary>Normalizes a presented device identity (trimmed, null when blank).</summary>
        /// <param name="deviceId">Device id value, possibly null.</param>
        /// <param name="sn">Fallback serial number value, possibly null.</param>
        public static string? NormalizeDeviceIdentity(string? deviceId, string? sn)
        {
            var trimmedId = deviceId?.Trim();
            if (!string.IsNullOrEmpty(trimmedId))
            {
                return trimmedId;
            }

            var trimmedSn = sn?.Trim();
            return string.IsNullOrEmpty(trimmedSn) ? null : trimmedSn;
        }

        /// <summary>Hash of a normalized device identity, or null when the identity is blank.</summary>
        /// <param name="identity">Normalized identity, possibly null.</param>
        public static string? HashDeviceIdentity(string? identity)
        {
            var normalized = identity?.Trim();
            return string.IsNullOrEmpty(normalized) ? null : Hash(normalized);
        }
    }
}
