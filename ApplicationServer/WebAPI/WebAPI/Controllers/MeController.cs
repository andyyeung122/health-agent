using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebAPI.Controllers;

[ApiController]
[Authorize]
[Route("me")]
public class MeController : ControllerBase
{
    // Straight from the validated token; the session check already ran.
    [HttpGet]
    public MeResponse Get() => new(User.FindFirstValue("sub")!, User.FindFirstValue("email")!);
}

public record MeResponse(string Id, string Email);
