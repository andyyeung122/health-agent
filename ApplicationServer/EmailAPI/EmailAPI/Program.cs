using EmailAPI;
using EmailAPI.Controllers;
using LoggingService;

var builder = WebApplication.CreateBuilder(args);
builder.AddAlerts(); // emails Error/Critical logs through EmailAPI
builder.Services.AddProblemDetails();

builder.Services.AddControllers();
builder.Services.AddHealthChecks();
// Fail at startup, not on the first email, if the SMTP server isn't configured.
builder.Services.AddOptions<SmtpOptions>().BindConfiguration("Smtp")
    .Validate(o => o.Host.Length > 0 && o.From.Length > 0, "Smtp:Host and Smtp:From must be set.")
    .ValidateOnStart();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddOptions<AlertRecipientsOptions>().BindConfiguration("Alerts")
    .Validate(o => o.To.Length > 0 && o.To.All(EmailsController.IsPlainAddress),
        "Alerts:To must list at least one plain email address.")
    .ValidateOnStart();

var app = builder.Build();

app.UseExceptionHandler(); // logs unhandled exceptions (which raises the alert); the caller gets a generic 500
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

public partial class Program; // for WebApplicationFactory in the integration tests
