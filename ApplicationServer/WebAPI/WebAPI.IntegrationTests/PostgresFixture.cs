using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Moq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using WebAPI.Data;

[assembly: AssemblyFixture(typeof(WebAPI.IntegrationTests.PostgresFixture))]

namespace WebAPI.IntegrationTests;

// One real Postgres container for the whole test run. The API under test points at it and is migrated once.
public sealed class PostgresFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    public const string SigningKey = "integration-tests-only-signing-key-0123456789";

    // Stands in for EmailAPI, so sign-ups in tests never touch the network.
    public Mock<IEmailClient> Email { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString())
        .UseSetting("Jwt:SigningKey", SigningKey)
        .UseSetting("EmailApi:BaseUrl", "http://emailapi.invalid") // never called: IEmailClient is replaced below
        .ConfigureTestServices(services => services.AddSingleton(Email.Object));

    // Registers a fresh user and returns a client that sends its bearer token.
    public async Task<(HttpClient Client, string Email, string Token)> CreateSignedInClient()
    {
        var ct = TestContext.Current.CancellationToken;
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var credentials = new { email, password = "correct horse battery" };
        var client = CreateClient();
        (await client.PostAsJsonAsync("/auth/register", credentials, ct)).EnsureSuccessStatusCode();
        var response = await client.PostAsJsonAsync("/auth/token", credentials, ct);
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, email, token);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
