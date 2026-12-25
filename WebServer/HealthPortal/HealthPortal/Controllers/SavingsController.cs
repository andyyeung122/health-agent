using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal.Controllers;

[ApiController]
[Authorize]
[Route("api/savings")]
[RequestSizeLimit(64 * 1024)]
public class SavingsController(IApiClient api, ILogger<SavingsController> logger) : ForwardingController(api, logger, "savings")
{
    [HttpPost("hospitals")]
    public Task<IActionResult> Hospitals(CancellationToken ct) => Forward(HttpMethod.Post, "savings/hospitals", ct, withBody: true);

    [HttpPost("charges")]
    public Task<IActionResult> Charges(CancellationToken ct) => Forward(HttpMethod.Post, "savings/charges", ct, withBody: true);

    [HttpPost("medicines")]
    public Task<IActionResult> Medicines(CancellationToken ct) => Forward(HttpMethod.Post, "savings/medicines", ct, withBody: true);
}
