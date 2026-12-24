using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebAPI.Savings;

namespace WebAPI.Controllers;

// Lookups in public data. POST, because the terms can reveal a health condition and addresses get logged.
// Nothing is stored, and no request says which bill it is for.
[ApiController]
[Authorize]
[Route("savings")]
[EnableRateLimiting(RateLimitPolicy)]
public partial class SavingsController(ICmsClient cms, ILogger<SavingsController> logger) : ControllerBase
{
    public const string RateLimitPolicy = "savings";
    public const int LookupsPerMinute = 20;

    [HttpPost("hospitals")]
    public async Task<IActionResult> Hospitals(HospitalSearch search, CancellationToken ct)
    {
        var name = search.Name?.Trim() ?? "";
        if (name.Length is < 3 or > 100)
            ModelState.AddModelError("name", "Enter 3 to 100 characters of the hospital's name.");
        CheckState(search.State);
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        return await Lookup(() => cms.FindHospitalsAsync(name, search.State!, ct));
    }

    [HttpPost("charges")]
    public async Task<IActionResult> Charges(ChargeSearch search, CancellationToken ct)
    {
        var code = search.Code?.Trim().ToUpperInvariant() ?? "";
        if (!ProcedureCode().IsMatch(code))
            ModelState.AddModelError("code", "Enter the 5-character code from your bill, such as 73721.");
        CheckState(search.State);
        if (search.Setting is not ("office" or "facility"))
            ModelState.AddModelError("setting", "Choose where the care was given.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        return await Lookup(() => cms.GetChargeAsync(code, UsStates.Names[search.State!], search.Setting == "facility", ct));
    }

    private void CheckState(string? state)
    {
        if (state is null || !UsStates.Names.ContainsKey(state))
            ModelState.AddModelError("state", "Choose a state.");
    }

    private async Task<IActionResult> Lookup<T>(Func<Task<T>> lookup)
    {
        try
        {
            return Ok(await lookup());
        }
        catch (SavingsSourceException ex)
        {
            logger.LogWarning("Savings lookup failed: {Reason}", ex.Message); // never the terms
            return Problem(title: $"{ex.Site} isn't answering right now. Please try again in a minute.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    [GeneratedRegex("^([0-9]{5}|[0-9]{4}[A-Z]|[A-Z][0-9]{4})$")]
    private static partial Regex ProcedureCode();
}

public record HospitalSearch(string? Name, string? State);

public record ChargeSearch(string? Code, string? State, string? Setting);
