using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace WebAPI.Auth;

// The spec's MFA rules (changing any of them needs approval).
public static class Mfa
{
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no 0/O/1/I/L
    public const int CodeLength = 8;
    public const int MaxFailedAttempts = 5;
    public const int MaxCodesSent = 5;
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DeviceLifetime = TimeSpan.FromDays(30);

    public static string NewCode() => RandomNumberGenerator.GetString(Alphabet, CodeLength);

    // Codes are compared case-insensitively, so hash and check the upper-case form.
    public static string Normalize(string code) => code.Trim().ToUpperInvariant();

    public static string NewDeviceToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    // A 256-bit random secret needs no salt or slow hash: SHA-256 is enough and lets us look it up.
    public static string HashDeviceToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
