using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal.Controllers;

// For routes that WebAPI answers and this app only passes through.
public abstract class ForwardingController(IApiClient api, ILogger logger, string service) : ControllerBase
{
    protected IApiClient Api => api;

    // WebAPI's status, body and the headers that matter for JSON and downloads, as they are.
    protected async Task<IActionResult> Forward(HttpMethod method, string path, CancellationToken ct, bool withBody = false)
    {
        HttpContent? content = null;
        if (withBody)
        {
            content = new StreamContent(Request.Body);
            if (Request.ContentType is { } type)
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
            content.Headers.ContentLength = Request.ContentLength;
        }

        HttpResponseMessage answer;
        try
        {
            answer = await Api.ForwardAsync(method, path, content, ct);
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }

        using (answer)
        {
            Response.StatusCode = (int)answer.StatusCode;
            var headers = answer.Content.Headers;
            if (headers.ContentType is { } contentType) Response.ContentType = contentType.ToString();
            if (headers.ContentLength is { } length) Response.ContentLength = length;
            if (headers.ContentDisposition is { } disposition) Response.Headers.ContentDisposition = disposition.ToString();
            if (answer.Headers.TryGetValues("X-Content-Type-Options", out var nosniff)) Response.Headers.XContentTypeOptions = nosniff.ToArray();
            await answer.Content.CopyToAsync(Response.Body, ct);
        }
        return new EmptyResult();
    }

    // Details go to the log only; the caller gets a generic 502.
    protected ObjectResult Unavailable(HttpRequestException ex)
    {
        logger.LogWarning(ex, "WebAPI request for {Service} failed", service);
        return Problem(title: $"The {service} service is unavailable.", statusCode: StatusCodes.Status502BadGateway);
    }
}
