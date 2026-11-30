namespace WebAPI.Models;

// One row per sign-in. Holds no cookie or token: only ids and timestamps.
public class UserSession
{
    public Guid Id { get; set; } // the JWT's "sid" claim
    public Guid UserId { get; set; }
    public DateTimeOffset SignedInAt { get; set; }
    public DateTimeOffset? SignedOutAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
