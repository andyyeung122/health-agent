namespace WebAPI;

public interface IEmailClient
{
    // Throws HttpRequestException (EmailAPI down or answered an error) or TaskCanceledException (timeout).
    Task SendWelcomeAsync(string to, CancellationToken ct);
}

// Typed HttpClient to EmailAPI (EmailApi:BaseUrl); only the network trusts the caller (spec decision 2).
public class EmailClient(HttpClient http) : IEmailClient
{
    public async Task SendWelcomeAsync(string to, CancellationToken ct) =>
        (await http.PostAsJsonAsync("emails/welcome", new { to }, ct)).EnsureSuccessStatusCode();
}
