namespace WebAPI;

public interface IEmailClient
{
    // Both throw HttpRequestException (EmailAPI down or answered an error) or TaskCanceledException (timeout).
    Task SendWelcomeAsync(string to, CancellationToken ct);
    Task SendMfaCodeAsync(string to, string code, CancellationToken ct);
}

// Typed HttpClient to EmailAPI (EmailApi:BaseUrl); only the network trusts the caller (spec decision 2).
public class EmailClient(HttpClient http) : IEmailClient
{
    public async Task SendWelcomeAsync(string to, CancellationToken ct) =>
        (await http.PostAsJsonAsync("emails/welcome", new { to }, ct)).EnsureSuccessStatusCode();

    public async Task SendMfaCodeAsync(string to, string code, CancellationToken ct) =>
        (await http.PostAsJsonAsync("emails/mfa-code", new { to, code }, ct)).EnsureSuccessStatusCode();
}
