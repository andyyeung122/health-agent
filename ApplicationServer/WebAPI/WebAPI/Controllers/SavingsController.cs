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
public partial class SavingsController(ICmsClient cms, IRxNavClient rxNav, INadacClient nadac, ILogger<SavingsController> logger) : ControllerBase
{
    public const string RateLimitPolicy = "savings";
    public const int LookupsPerMinute = 20;
    public const int MaxChoices = 10;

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

    [HttpPost("medicines")]
    public async Task<IActionResult> Medicines(MedicineSearch search, CancellationToken ct)
    {
        var name = search.Name?.Trim() ?? "";
        if (name.Length is < 3 or > 200) // 200: a combination's full name, picked from the choices, can be long
            ModelState.AddModelError("name", "Enter 3 to 200 characters of the medicine's name.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);
        return await Lookup(async () =>
        {
            var match = await rxNav.FindGenericsAsync(name, ct);
            return match.Generics is [var generic]
                ? new MedicineResult(match.Brand, generic.Name, [], false, match.Source, await PharmacyCostOf(generic, ct))
                : new MedicineResult(match.Brand, null, match.Generics.Take(MaxChoices).Select(g => g.Name).ToList(), match.Generics.Count > MaxChoices, match.Source, null);
        });
    }

    // A price that can't be read never hides the generic.
    private async Task<PharmacyCost> PharmacyCostOf(GenericMedicine generic, CancellationToken ct)
    {
        try
        {
            var price = await nadac.GetPriceAsync(await rxNav.GetProductCodesAsync(generic.Rxcui, ct), ct);
            return price is null ? new PharmacyCost("notFound") : new PharmacyCost("ok", price.Low, price.High, price.Unit, price.Source);
        }
        catch (SavingsSourceException ex)
        {
            LogFailure(ex);
            return new PharmacyCost("unavailable");
        }
    }

    private void LogFailure(SavingsSourceException ex) => logger.LogWarning("Savings lookup failed: {Reason}", ex.Message); // never the terms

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
            LogFailure(ex);
            return Problem(title: $"{ex.Site} isn't answering right now. Please try again in a minute.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    [GeneratedRegex("^([0-9]{5}|[0-9]{4}[A-Z]|[A-Z][0-9]{4})$")]
    private static partial Regex ProcedureCode();
}

public record HospitalSearch(string? Name, string? State);

public record ChargeSearch(string? Code, string? State, string? Setting);

public record MedicineSearch(string? Name);

// One product matched: Generic and PharmacyCost. Several: Choices. None: neither.
public record MedicineResult(string? Brand, string? Generic, IReadOnlyList<string> Choices, bool More, SavingsSource Source, PharmacyCost? PharmacyCost);

// Status is "ok", "notFound" or "unavailable"; the rest is set only for "ok".
public record PharmacyCost(string Status, decimal? Low = null, decimal? High = null, string? Unit = null, SavingsSource? Source = null);
