namespace WebAPI.Models;

// One pending email-code sign-in. The code itself is never stored: only its salted hash.
public class MfaChallenge
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string CodeHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
    public int CodesSent { get; set; }
    public DateTimeOffset LastSentAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}
