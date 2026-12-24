using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal.Controllers;

[ApiController]
[Authorize]
[Route("api/bills")]
public class BillsController(IApiClient api, ILogger<BillsController> logger) : ForwardingController(api, logger, "bills")
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BillDto>>> Get(CancellationToken ct)
    {
        try
        {
            return Ok(await Api.GetBillsAsync(ct));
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
}
