using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace WebAPI.IntegrationTests;

// The real store against Azurite, as the app registers it.
public class BillFileStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private IBillFileStore Store => fixture.Services.GetRequiredService<IBillFileStore>();

    [Fact]
    public async Task Save_Open_Delete()
    {
        var name = Guid.NewGuid().ToString();
        var bytes = new byte[300_000];
        Random.Shared.NextBytes(bytes);

        await Store.SaveAsync(name, new MemoryStream(bytes), Ct);
        await using (var stored = await Store.OpenAsync(name, Ct))
        {
            var copy = new MemoryStream();
            await stored.CopyToAsync(copy, Ct);
            Assert.Equal(bytes, copy.ToArray());
        }

        await Store.DeleteAsync(name, Ct);
        await Assert.ThrowsAnyAsync<Exception>(() => Store.OpenAsync(name, Ct));
        await Store.DeleteAsync(name, Ct); // deleting twice is harmless
    }

    [Fact]
    public async Task AFile_IsNotReadableWithoutCredentials()
    {
        var name = Guid.NewGuid().ToString();
        await Store.SaveAsync(name, new MemoryStream("%PDF-1.7 secret"u8.ToArray()), Ct);

        using var anonymous = new HttpClient();
        var response = await anonymous.GetAsync($"{fixture.BlobEndpoint}/{BlobBillFileStore.ContainerName}/{name}", Ct);

        Assert.False(response.IsSuccessStatusCode, $"anonymous read answered {(int)response.StatusCode}");
        Assert.DoesNotContain("secret", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public void WithoutAConnectionString_TheAppDoesNotStart()
    {
        using var app = fixture.WithWebHostBuilder(b => b.UseSetting("BillFiles:ConnectionString", ""));

        var ex = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        Assert.Contains("BillFiles:ConnectionString", ex.ToString());
    }
}
