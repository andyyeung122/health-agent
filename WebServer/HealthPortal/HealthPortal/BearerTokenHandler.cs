using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;

namespace HealthPortal;

// Adds the signed-in user's JWT (kept inside the encrypted cookie) to every WebAPI call.
public class BearerTokenHandler(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Headers.Authorization is null && accessor.HttpContext is { } context
            && await context.GetTokenAsync("access_token") is { } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, ct);
    }
}
