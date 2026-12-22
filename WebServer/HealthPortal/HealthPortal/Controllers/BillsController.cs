using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal.Controllers;

[ApiController]
[Authorize]
[Route("api/bills")]
public class BillsController(IApiClient api, ILogger<BillsController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BillDto>>> Get(CancellationToken ct)
    {
        try
        {
            return Ok(await api.GetBillsAsync(ct));
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }
    }

    // WebAPI checks the upload; here it is streamed through unparsed. 10 MB file + room for the form around it.
    // No parameters, not even a CancellationToken: any parameter makes MVC read the whole form before the action runs.
    [HttpPost]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public Task<IActionResult> Upload() => Forward(HttpMethod.Post, "bills", HttpContext.RequestAborted, withBody: true);

    [HttpGet("{id:int}")]
    public Task<IActionResult> Detail(int id, CancellationToken ct) => Forward(HttpMethod.Get, $"bills/{id}", ct);

    [HttpGet("{id:int}/file")]
    public Task<IActionResult> Download(int id, CancellationToken ct) => Forward(HttpMethod.Get, $"bills/{id}/file", ct);

    [HttpPost("{id:int}/line-items")]
    [RequestSizeLimit(64 * 1024)] // a description and an amount
    public Task<IActionResult> AddLineItem(int id, CancellationToken ct) =>
        Forward(HttpMethod.Post, $"bills/{id}/line-items", ct, withBody: true);

    [HttpPatch("{id:int}/status")]
    [RequestSizeLimit(64 * 1024)]
    public Task<IActionResult> MoveStatus(int id, CancellationToken ct) =>
        Forward(HttpMethod.Patch, $"bills/{id}/status", ct, withBody: true);

    [HttpDelete("{id:int}/line-items/{itemId:int}")]
    public Task<IActionResult> RemoveLineItem(int id, int itemId, CancellationToken ct) =>
        Forward(HttpMethod.Delete, $"bills/{id}/line-items/{itemId}", ct);

    // WebAPI's status, body and the headers that matter for JSON and downloads, as they are.
    private async Task<IActionResult> Forward(HttpMethod method, string path, CancellationToken ct, bool withBody = false)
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
            answer = await api.ForwardAsync(method, path, content, ct);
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
    private ObjectResult Unavailable(HttpRequestException ex)
    {
        logger.LogWarning(ex, "WebAPI request for bills failed");
        return Problem(title: "The bills service is unavailable.", statusCode: StatusCodes.Status502BadGateway);
    }
}
