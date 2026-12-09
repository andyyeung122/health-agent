using System.Net.Mail;
using EmailAPI.Templates;
using Microsoft.AspNetCore.Mvc;

namespace EmailAPI.Controllers;

// Template endpoints only: there is deliberately no "send any text" endpoint, so this can't be used as a relay.
[ApiController]
[Route("emails")]
public class EmailsController(IEmailSender sender, ILogger<EmailsController> logger) : ControllerBase
{
    [HttpPost("welcome")]
    public async Task<IActionResult> Welcome(WelcomeRequest request, CancellationToken ct)
    {
        if (!IsPlainAddress(request.To))
        {
            ModelState.AddModelError(nameof(request.To), "Enter one plain email address.");
            return BadRequest(new ValidationProblemDetails(ModelState));
        }

        try
        {
            await sender.SendAsync(WelcomeEmail.For(request.To), ct);
            return NoContent();
        }
        catch (EmailDeliveryException ex)
        {
            // Never log the recipient or body; the exception says what the mail server refused.
            logger.LogError(ex, "Welcome email could not be sent.");
            return Problem(title: "The email could not be sent.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    // One bare address only: no display name, no list, no line breaks (header injection).
    private static bool IsPlainAddress(string to) =>
        MailAddress.TryCreate(to, out var address) && address.Address == to && string.IsNullOrEmpty(address.DisplayName);
}

public record WelcomeRequest(string To);
