using System.Net.Mail;
using System.Text.RegularExpressions;
using EmailAPI.Templates;
using Microsoft.AspNetCore.Mvc;

namespace EmailAPI.Controllers;

// Template endpoints only: there is deliberately no "send any text" endpoint, so this can't be used as a relay.
[ApiController]
[Route("emails")]
public partial class EmailsController(IEmailSender sender, ILogger<EmailsController> logger) : ControllerBase
{
    [HttpPost("welcome")]
    public Task<IActionResult> Welcome(WelcomeRequest request, CancellationToken ct) =>
        Send(request.To, () => WelcomeEmail.For(request.To), ct);

    [HttpPost("mfa-code")]
    public Task<IActionResult> MfaCode(MfaCodeRequest request, CancellationToken ct)
    {
        // Only a code-shaped value gets into the body, so callers can't inject their own text.
        if (!MfaCodeShape().IsMatch(request.Code ?? ""))
            ModelState.AddModelError(nameof(request.Code), "The code must be 8 letters or digits.");
        return Send(request.To, () => MfaCodeEmail.For(request.To, request.Code!), ct);
    }

    private async Task<IActionResult> Send(string to, Func<EmailMessage> build, CancellationToken ct)
    {
        if (!IsPlainAddress(to))
            ModelState.AddModelError("To", "Enter one plain email address.");
        if (!ModelState.IsValid)
            return BadRequest(new ValidationProblemDetails(ModelState));

        try
        {
            await sender.SendAsync(build(), ct);
            return NoContent();
        }
        catch (EmailDeliveryException ex)
        {
            // Never log the recipient, body or code; the exception says what the mail server refused.
            logger.LogError(ex, "Email could not be sent.");
            return Problem(title: "The email could not be sent.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    // One bare address only: no display name, no list, no line breaks (header injection).
    private static bool IsPlainAddress(string? to) =>
        MailAddress.TryCreate(to, out var address) && address.Address == to && string.IsNullOrEmpty(address.DisplayName);

    [GeneratedRegex("^[A-Za-z0-9]{8}$")]
    private static partial Regex MfaCodeShape();
}

public record WelcomeRequest(string To);

public record MfaCodeRequest(string To, string Code);
