using System.Text.Json;
using System.Text.Json.Serialization;
using HealthPortal;
using LoggingService;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
builder.AddAlerts(); // emails Error/Critical logs through EmailAPI
builder.Services.AddProblemDetails();

// Fail at startup, not on the first request, if the API address is missing.
var apiBaseUrl = builder.Configuration["Api:BaseUrl"]
    ?? throw new InvalidOperationException("Api:BaseUrl is not configured.");

builder.Services.AddControllers(o => o.Filters.Add<CsrfFilter>()).AddJsonOptions(o =>
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddHealthChecks();

// Containers persist the keys that decrypt the cookies, so a restart doesn't sign everyone out.
// Unset (the dev loop): the default per-user key store.
// shortcut: the keys sit unencrypted on the volume; protect them with Key Vault in the cloud delta.
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keysPath));

// .NET 10 answers 401/403 (no login redirect) for [ApiController] endpoints by itself.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "ha_session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.SlidingExpiration = false; // absolute: the cookie dies with the JWT (ExpiresUtc set at sign-in)
    // The cookie alone outlives a sign-out (a copied cookie still decrypts), so ask WebAPI whether
    // the session behind it is still open. Runs once per request that carries the cookie.
    o.Events.OnValidatePrincipal = async ctx =>
    {
        var token = ctx.Properties.GetTokenValue("access_token");
        var api = ctx.HttpContext.RequestServices.GetRequiredService<IApiClient>();
        if (token is null || !await api.IsSessionActiveAsync(token, ctx.HttpContext.RequestAborted))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<BearerTokenHandler>();
builder.Services.AddHttpClient<IApiClient, ApiClient>(c => c.BaseAddress = new Uri(apiBaseUrl))
    .AddHttpMessageHandler<BearerTokenHandler>();

var app = builder.Build();

app.UseExceptionHandler(); // logs unhandled exceptions (which raises the alert); the caller gets a generic 500
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();

public partial class Program;
