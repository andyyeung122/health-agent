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
            // Details go to the log only; the caller gets a generic 502.
            logger.LogWarning(ex, "WebAPI request for bills failed");
            return Problem(title: "The bills service is unavailable.", statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
