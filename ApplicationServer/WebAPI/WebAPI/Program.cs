using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.Text.Json;
using Azure.Storage.Blobs;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using LoggingService;
using WebAPI;
using WebAPI.Auth;
using WebAPI.Data;
using WebAPI.Controllers;
using WebAPI.Models;
using WebAPI.Savings;

var builder = WebApplication.CreateBuilder(args);
builder.AddAlerts(); // emails Error/Critical logs through EmailAPI
builder.Services.AddProblemDetails();

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());
// Accounts only (no Identity cookies): the BFF owns the session. Default hasher = salted PBKDF2 (IdentityV3).
builder.Services.AddIdentityCore<AppUser>(o =>
    {
        // Length over complexity (NIST SP 800-63B).
        o.Password.RequiredLength = 12;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequiredUniqueChars = 1;
        o.User.RequireUniqueEmail = true;
        o.User.AllowedUserNameCharacters = ""; // username = email, already validated; allows e.g. o'brien@...
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        o.Lockout.AllowedForNewUsers = true;
    })
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<JwtOptions>().BindConfiguration("Jwt")
    .Validate(o => Encoding.UTF8.GetByteCount(o.SigningKey) >= 32,
        "Jwt:SigningKey must be set to at least 32 bytes (locally: dotnet user-secrets set \"Jwt:SigningKey\" ...).")
    .ValidateOnStart();
builder.Services.AddSingleton<TokenService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddAuthorization();
// Built from the validated JwtOptions (not builder.Configuration) so the key check above and test overrides apply.
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((o, jwt) =>
    {
        o.MapInboundClaims = false; // keep "sub", "email", "sid" as issued
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = JwtOptions.Issuer,
            ValidAudience = JwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Value.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        o.Events = new JwtBearerEvents
        {
            // A valid signature isn't enough: the session must exist, be this user's, and not be signed out.
            OnTokenValidated = async context =>
            {
                var principal = context.Principal!;
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var live = Guid.TryParse(principal.FindFirstValue("sid"), out var sid)
                    && Guid.TryParse(principal.FindFirstValue("sub"), out var userId)
                    && await db.UserSessions.AnyAsync(
                        s => s.Id == sid && s.UserId == userId && s.SignedOutAt == null, context.HttpContext.RequestAborted);
                if (!live)
                    context.Fail("The session is unknown, another user's, or signed out.");
            },
        };
    });
builder.Services.AddHealthChecks();

// Fail at startup, not on the first use, if a required setting is missing. Not under EF's tools or migration bundle:
// they build this host only for AppDbContext, and the `migrate` container has just the connection string.
string Required(string key, string message) =>
    builder.Configuration[key] is { Length: > 0 } value ? value
    : EF.IsDesignTime ? "" : throw new InvalidOperationException(message);

var emailApiBaseUrl = Required("EmailApi:BaseUrl", "EmailApi:BaseUrl is not configured.");
builder.Services.AddHttpClient<IEmailClient, EmailClient>(c =>
{
    c.BaseAddress = new Uri(emailApiBaseUrl);
    c.Timeout = TimeSpan.FromSeconds(5); // sign-up waits at most this long for the welcome email
});
// Uploaded bill files (Azurite locally, Azure Blob Storage in `cloud`). Required, like EmailApi:BaseUrl.
var billFiles = Required("BillFiles:ConnectionString",
    "BillFiles:ConnectionString is not configured (locally: UseDevelopmentStorage=true with Azurite running).");
// A user is waiting: give up after about 2 s of retries, not the SDK's default of 5 retries (~25 s).
var blobOptions = new BlobClientOptions
{
    Retry = { MaxRetries = 2, Delay = TimeSpan.FromSeconds(0.5), MaxDelay = TimeSpan.FromSeconds(2), NetworkTimeout = TimeSpan.FromSeconds(30) },
};
builder.Services.AddSingleton<IBillFileStore>(_ => new BlobBillFileStore(new BlobContainerClient(billFiles, BlobBillFileStore.ContainerName, blobOptions)));
// Public data for `savings-finder`. No HttpClient logs: the addresses can hold search terms.
static void PublicData(HttpClient c, string baseUrl)
{
    c.BaseAddress = new Uri(baseUrl);
    c.Timeout = TimeSpan.FromSeconds(10);
    c.MaxResponseContentBufferSize = 2 * 1024 * 1024;
    // data.cms.gov answers 403 to callers that don't say what they are.
    c.DefaultRequestHeaders.UserAgent.ParseAdd("savings-lookup/1.0 (.NET HttpClient; public data lookup)");
}
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<ICmsClient, CmsClient>(c => PublicData(c, CmsClient.BaseUrl)).RemoveAllLoggers();
builder.Services.AddHttpClient<IRxNavClient, RxNavClient>(c => PublicData(c, RxNavClient.BaseUrl)).RemoveAllLoggers();
builder.Services.AddHttpClient<INadacClient, NadacClient>(c => PublicData(c, NadacClient.BaseUrl)).RemoveAllLoggers();
builder.Services.AddRateLimiter(o =>
{
    o.AddPolicy(SavingsController.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue("sub") ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = SavingsController.LookupsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    o.OnRejected = async (context, _) => await Results.Problem(
        title: $"You can search {SavingsController.LookupsPerMinute} times a minute. Please wait a minute and try again.",
        statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
});
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) =>
{
    // Lets client tools send "Authorization: Bearer <jwt>" from /auth/token.
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
    };
    return Task.CompletedTask;
}));

var app = builder.Build();

app.UseExceptionHandler(); // logs unhandled exceptions (which raises the alert); the caller gets a generic 500
if (app.Environment.IsDevelopment())
    app.MapOpenApi(); // /openapi/v1.json; never exposed in Production

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter(); // after authentication: the limit is per user
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
