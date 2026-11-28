using System.Text.Json;
using System.Text.Json.Serialization;
using HealthPortal;

var builder = WebApplication.CreateBuilder(args);

// Fail at startup, not on the first request, if the API address is missing.
var apiBaseUrl = builder.Configuration["Api:BaseUrl"]
    ?? throw new InvalidOperationException("Api:BaseUrl is not configured.");

builder.Services.AddControllers().AddJsonOptions(o =>
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddHealthChecks();
builder.Services.AddHttpClient<IApiClient, ApiClient>(c => c.BaseAddress = new Uri(apiBaseUrl));

var app = builder.Build();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
