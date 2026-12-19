using System.Net.Mail;
using System.Text.RegularExpressions;
using EmailAPI.Templates;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EmailAPI.Controllers;

// Template endpoints only: there is deliberately no "send any text" endpoint, so this can't be used as a relay.
[ApiController]
[Route("emails")]
public partial class EmailsController(IEmailSender sender, ILogger<EmailsController> logger,
    IOptions<AlertRecipientsOptions> alertRecipients) : ControllerBase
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
        return await Deliver([build()], ct);
    }

    // Free text (a template, stack traces) is allowed here only because the recipients come from
    // config (Alerts:To), never from the caller: it can't relay mail to anyone else (spec/SPEC-logging.md).
    [HttpPost("alert")]
    public async Task<IActionResult> Alert(AlertRequest alert, CancellationToken ct)
    {
        if (alert.Level is not ("Error" or "Critical"))
            ModelState.AddModelError(nameof(alert.Level), "The level must be Error or Critical.");
        foreach (var (field, value) in new[] { (nameof(alert.App), alert.App), (nameof(alert.Environment), alert.Environment),
                     (nameof(alert.Instance), alert.Instance), (nameof(alert.Category), alert.Category) })
            if (!SubjectSafe().IsMatch(value ?? ""))
                ModelState.AddModelError(field, "Use 1 to 200 letters, digits, '.', '_', '-' or '+'.");
        if (alert.Template is not { Length: > 0 and <= MaxTemplateLength })
            ModelState.AddModelError(nameof(alert.Template), $"The template must be 1 to {MaxTemplateLength} characters.");
        if (alert.Exceptions is { Length: > MaxExceptionsLength })
            ModelState.AddModelError(nameof(alert.Exceptions), $"At most {MaxExceptionsLength} characters.");
        if (alert.TraceId is not null && !TraceIdShape().IsMatch(alert.TraceId))
            ModelState.AddModelError(nameof(alert.TraceId), "A trace id is 32 lowercase hex digits.");
        if (alert.Suppressed < 0)
            ModelState.AddModelError(nameof(alert.Suppressed), "Can't be negative.");
        if (!ModelState.IsValid)
            return BadRequest(new ValidationProblemDetails(ModelState));

        // The top exception type goes into the subject only if it is header-safe; otherwise the category.
        var topType = (alert.Exceptions ?? "").Split('\n', 2)[0];
        var topic = SubjectSafe().IsMatch(topType) ? topType : alert.Category;
        return await Deliver(alertRecipients.Value.To.Select(to => AlertEmail.For(to, alert, topic)), ct);
    }

    private async Task<IActionResult> Deliver(IEnumerable<EmailMessage> messages, CancellationToken ct)
    {
        try
        {
            foreach (var message in messages)
                await sender.SendAsync(message, ct);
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
    internal static bool IsPlainAddress(string? to) =>
        MailAddress.TryCreate(to, out var address) && address.Address == to && string.IsNullOrEmpty(address.DisplayName);

    [GeneratedRegex("^[A-Za-z0-9]{8}$")]
    private static partial Regex MfaCodeShape();

    // Same limits as LoggingService.Alert.
    private const int MaxTemplateLength = 1_000, MaxExceptionsLength = 16 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9._+\-]{1,200}$")]
    private static partial Regex SubjectSafe();

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex TraceIdShape();
}

public record WelcomeRequest(string To);

public record MfaCodeRequest(string To, string Code);

// LoggingService.Alert's JSON. Deliberately no recipient. Exceptions may be empty (no exception), hence nullable.
public record AlertRequest(string App, string Environment, string Instance, string Level, string Category, int EventId,
    string Template, string? Exceptions, string? TraceId, DateTimeOffset OccurredAt, int Suppressed);
