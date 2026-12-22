using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Moq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;
using WebAPI.Data;
using WebAPI.Models;

[assembly: AssemblyFixture(typeof(WebAPI.IntegrationTests.PostgresFixture))]

namespace WebAPI.IntegrationTests;

// One real Postgres and one Azurite (blob storage) for the whole test run. The API under test points at
// both, and the database is migrated once.
public sealed class PostgresFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();
    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0")
        .WithInMemoryPersistence().Build();

    public string BlobEndpoint => _azurite.GetBlobEndpoint();
    public string BillFilesConnectionString => _azurite.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _azurite.StartAsync());
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    public const string SigningKey = "integration-tests-only-signing-key-0123456789";

    // Stands in for EmailAPI, so sign-ups in tests never touch the network.
    public Mock<IEmailClient> Email { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString())
        .UseSetting("Jwt:SigningKey", SigningKey)
        .UseSetting("BillFiles:ConnectionString", BillFilesConnectionString)
        .UseSetting("EmailApi:BaseUrl", "http://emailapi.invalid") // never called: IEmailClient is replaced below
        .UseSetting("Alerts:EmailApiBaseUrl", "") // off: Development config points at localhost:5300
        .ConfigureTestServices(services => services.AddSingleton(Email.Object));

    public const string Password = "correct horse battery";

    // The newest sign-in code the mocked EmailAPI was asked to send to this address.
    public string LastCodeSentTo(string email) => Email.Invocations.ToArray()
        .Where(i => i.Method.Name == nameof(IEmailClient.SendMfaCodeAsync) && (string?)i.Arguments[0] == email)
        .Select(i => (string)i.Arguments[1]!).Last();

    public async Task<HttpResponseMessage> Register(string email, WebApplicationFactory<Program>? app = null) =>
        await (app ?? this).CreateClient().PostAsJsonAsync("/auth/register", new { email, password = Password }, TestContext.Current.CancellationToken);

    // Password, then the emailed code, as a browser would. Returns the verify response body.
    public async Task<JsonElement> SignIn(string email, bool trustDevice = false, WebApplicationFactory<Program>? app = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var client = (app ?? this).CreateClient();
        var started = await client.PostAsJsonAsync("/auth/token", new { email, password = Password }, ct);
        started.EnsureSuccessStatusCode();
        var challengeId = (await started.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("challengeId").GetGuid();
        var verified = await client.PostAsJsonAsync("/auth/mfa/verify", new { challengeId, code = LastCodeSentTo(email), trustDevice }, ct);
        verified.EnsureSuccessStatusCode();
        return await verified.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    // The same server, another database (created by whoever migrates it).
    public string ConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = database }.ConnectionString;

    public async Task<string> CreateUser()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        (await Register(email)).EnsureSuccessStatusCode();
        return email;
    }

    public async Task<Guid> UserId(string email)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    // A fictional bill owned by this user, straight into the database. Returns its id.
    public async Task<int> AddBill(string ownerEmail, DateOnly serviceDate, decimal? savedAmount = null, int lineItems = 0,
        BillStatus status = BillStatus.Uploaded)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var bill = new Bill
        {
            OwnerId = await UserId(ownerEmail),
            ProviderName = "Northgate Imaging",
            Description = "MRI, left knee",
            ServiceDate = serviceDate,
            BilledAmount = 1840.00m,
            SavedAmount = savedAmount,
            Status = status,
            FileName = Guid.NewGuid().ToString(),
            FileType = "application/pdf",
        };
        db.Bills.Add(bill);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        for (var i = 1; i <= lineItems; i++)
            db.BillLineItems.Add(new BillLineItem { BillId = bill.Id, Description = $"Item {i}", Amount = 10m * i });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return bill.Id;
    }

    public async Task<List<int>> BillsOf(string email)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var owner = await UserId(email);
        return await db.Bills.Where(b => b.OwnerId == owner).Select(b => b.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    // Registers a fresh user and returns a client that sends its bearer token.
    public async Task<(HttpClient Client, string Email, string Token)> CreateSignedInClient()
    {
        var email = await CreateUser();
        var token = (await SignIn(email)).GetProperty("accessToken").GetString()!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, email, token);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _azurite.DisposeAsync();
    }
}
