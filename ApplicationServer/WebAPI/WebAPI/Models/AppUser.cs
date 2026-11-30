using Microsoft.AspNetCore.Identity;

namespace WebAPI.Models;

// Guid keys so user ids can't be guessed by counting.
public class AppUser : IdentityUser<Guid>;
