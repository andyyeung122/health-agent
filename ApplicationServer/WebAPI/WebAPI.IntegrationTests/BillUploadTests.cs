using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using WebAPI.Data;

namespace WebAPI.IntegrationTests;

public class BillUploadTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const int TenMegabytes = 10 * 1024 * 1024;

    public static byte[] Pdf(int length = 2_000)
    {
        var bytes = new byte[length];
        Random.Shared.NextBytes(bytes);
        "%PDF-1.7"u8.CopyTo(bytes);
        return bytes;
    }

    private static Dictionary<string, string> Fields() => new()
    {
        ["providerName"] = "Northgate Imaging",
        ["description"] = "MRI, left knee",
        ["serviceDate"] = "2026-10-02",
        ["billedAmount"] = "1840.00",
    };

    public static Task<HttpResponseMessage> Upload(HttpClient client, byte[]? file, Dictionary<string, string>? fields = null,
        string fileName = "scan.pdf", string contentType = "application/pdf")
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields ?? Fields())
            form.Add(new StringContent(value), name);
        if (file is not null)
        {
            var part = new ByteArrayContent(file);
            part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            form.Add(part, "file", fileName);
        }
        return client.PostAsync("/bills", form, Ct);
    }

    private static async Task<int> CreatedId(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();
    }

    // The app with its file store replaced, to see what it was asked to store.
    private (WebApplicationFactory<Program> App, Mock<IBillFileStore> Store) WithStore()
    {
        var store = new Mock<IBillFileStore>();
        var app = fixture.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(store.Object)));
        return (app, store);
    }

    private static HttpClient As(WebApplicationFactory<Program> app, string token)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Upload_List_Detail_Download()
    {
        var (client, _, _) = await fixture.CreateSignedInClient();
        var file = Pdf(300_000);

        var id = await CreatedId(await Upload(client, file));

        var list = await client.GetFromJsonAsync<JsonElement>("/bills", Ct);
        Assert.Equal(id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetInt32());

        var detail = await client.GetFromJsonAsync<JsonElement>($"/bills/{id}", Ct);
        Assert.Equal("Northgate Imaging", detail.GetProperty("providerName").GetString());
        Assert.Equal("2026-10-02", detail.GetProperty("serviceDate").GetString());
        Assert.Equal(1840.00m, detail.GetProperty("billedAmount").GetDecimal());
        Assert.Equal("uploaded", detail.GetProperty("status").GetString());

        var download = await client.GetAsync($"/bills/{id}/file", Ct);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(file, await download.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal($"bill-{id}.pdf", download.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal("nosniff", Assert.Single(download.Headers.GetValues("X-Content-Type-Options")));
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 }, "image/jpeg", "jpg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1 }, "image/png", "png")]
    public async Task Photos_KeepTheirType(byte[] file, string type, string extension)
    {
        var (client, _, _) = await fixture.CreateSignedInClient();

        // The client's name and Content-Type are ignored: the bytes decide.
        var id = await CreatedId(await Upload(client, file, fileName: "x.pdf", contentType: "application/pdf"));

        var download = await client.GetAsync($"/bills/{id}/file", Ct);
        Assert.Equal(type, download.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"bill-{id}.{extension}", download.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
    }

    [Fact]
    public async Task TenMegabytes_Pass_OneByteMore_Is413()
    {
        var (client, _, _) = await fixture.CreateSignedInClient();

        await CreatedId(await Upload(client, Pdf(TenMegabytes)));
        var tooBig = await Upload(client, Pdf(TenMegabytes + 1));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Single((await client.GetFromJsonAsync<JsonElement>("/bills", Ct)).EnumerateArray());
    }

    public static TheoryData<string, string?, string> BadFields => new()
    {
        { "providerName", "", "providerName" },
        { "providerName", "   ", "providerName" },
        { "providerName", new string('a', 201), "providerName" },
        { "providerName", null, "providerName" },
        { "description", "", "description" },
        { "description", new string('a', 501), "description" },
        { "serviceDate", "02/10/2026", "serviceDate" },
        { "serviceDate", "2026-13-01", "serviceDate" },
        { "serviceDate", "2999-01-01", "serviceDate" },
        { "billedAmount", "0", "billedAmount" },
        { "billedAmount", "-5", "billedAmount" },
        { "billedAmount", "12.345", "billedAmount" },
        { "billedAmount", "100000000.00", "billedAmount" },
        { "billedAmount", "1,840.00", "billedAmount" },
        { "billedAmount", "abc", "billedAmount" },
    };

    [Theory]
    [MemberData(nameof(BadFields))]
    public async Task EachFieldRule_Is400_AndNothingIsStored(string field, string? value, string errorKey)
    {
        var (_, email, token) = await fixture.CreateSignedInClient();
        var (app, store) = WithStore();
        using var _ = app;
        var fields = Fields();
        if (value is null) fields.Remove(field); else fields[field] = value;

        var response = await Upload(As(app, token), Pdf(), fields);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.Equal([errorKey], errors.EnumerateObject().Select(e => e.Name));
        store.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(await fixture.BillsOf(email));
    }

    [Theory]
    [InlineData("hello, I am really a text file")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ANonPdfOrMissingFile_Is400_AndNothingIsStored(string? content)
    {
        var (_, email, token) = await fixture.CreateSignedInClient();
        var (app, store) = WithStore();
        using var _ = app;

        var response = await Upload(As(app, token), content is null ? null : System.Text.Encoding.UTF8.GetBytes(content));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.Equal(["file"], errors.EnumerateObject().Select(e => e.Name));
        store.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(await fixture.BillsOf(email));
    }

    [Fact]
    public async Task WhenTheInsertFails_TheStoredFileIsDeleted()
    {
        var (_, email, token) = await fixture.CreateSignedInClient();
        var (app, store) = WithStore();
        using var _ = app;
        string? saved = null;
        // Deleting the owner while the file is being stored makes the bill's insert fail for real (foreign key).
        store.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns(async (string name, Stream _, CancellationToken ct) =>
            {
                saved = name;
                using var scope = fixture.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(u => u.Email == email).ExecuteDeleteAsync(ct);
            });

        var response = await Upload(As(app, token), Pdf());

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotNull(saved);
        store.Verify(s => s.DeleteAsync(saved, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StorageDown_IsAGeneric500()
    {
        var (_, _, token) = await fixture.CreateSignedInClient();
        var dead = Regex.Replace(fixture.BillFilesConnectionString, @"BlobEndpoint=http://[^/;]+", "BlobEndpoint=http://127.0.0.1:1");
        using var app = fixture.WithWebHostBuilder(b => b.UseSetting("BillFiles:ConnectionString", dead));

        var watch = Stopwatch.StartNew();
        var response = await Upload(As(app, token), Pdf());
        watch.Stop();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("127.0.0.1", await response.Content.ReadAsStringAsync(Ct));
        TestContext.Current.SendDiagnosticMessage($"storage down: 500 after {watch.Elapsed.TotalSeconds:F1} s");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed.TotalSeconds:F1} s");
    }

    // Every route with a bill id: each new endpoint gets a row here.
    [Theory]
    [InlineData("GET", "/bills/{id}", null)]
    [InlineData("GET", "/bills/{id}/file", null)]
    [InlineData("POST", "/bills/{id}/line-items", """{"description":"MRI","amount":10}""")]
    [InlineData("DELETE", "/bills/{id}/line-items/{item}", null)]
    [InlineData("PATCH", "/bills/{id}/status", """{"status":"reviewing"}""")]
    public async Task AnotherUsersBill_Is404_AndUnchanged(string method, string path, string? json)
    {
        var (owner, _, _) = await fixture.CreateSignedInClient();
        var (stranger, _, _) = await fixture.CreateSignedInClient();
        var id = await CreatedId(await Upload(owner, Pdf()));
        var item = await CreatedId(await owner.PostAsJsonAsync($"/bills/{id}/line-items", new { description = "Scan", amount = 5 }, Ct));
        var before = await owner.GetStringAsync($"/bills/{id}", Ct);
        HttpRequestMessage Request(string bill) => new(new HttpMethod(method), path.Replace("{id}", bill).Replace("{item}", item.ToString()))
        {
            Content = json is null ? null : new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.SendAsync(Request(id.ToString()), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.SendAsync(Request("999999"), Ct)).StatusCode);
        Assert.Equal(before, await owner.GetStringAsync($"/bills/{id}", Ct));
        Assert.True((await owner.SendAsync(Request(id.ToString()), Ct)).IsSuccessStatusCode); // the same request works for the owner
    }
}
