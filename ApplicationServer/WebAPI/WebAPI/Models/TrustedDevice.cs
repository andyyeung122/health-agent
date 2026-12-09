namespace WebAPI.Models;

// A browser that passed MFA with "trust this device". Only a SHA-256 hash of its secret is stored.
public class TrustedDevice
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
}
