using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebAPI.Data;
using WebAPI.Models;

namespace WebAPI.Controllers;

[ApiController]
[Authorize]
[Route("bills")]
public class BillsController(AppDbContext db, IBillFileStore files, TimeProvider time) : ControllerBase
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    private const decimal MaxAmount = 99_999_999.99m; // numeric(10,2)

    private Guid UserId => Guid.Parse(User.FindFirstValue("sub")!);

    // Every query starts here: someone else's bill is indistinguishable from a missing one.
    private IQueryable<Bill> MyBills => db.Bills.Where(b => b.OwnerId == UserId);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BillDto>>> Get(CancellationToken ct) =>
        await MyBills
            .OrderByDescending(b => b.ServiceDate)
            .Select(b => new BillDto(b.Id, b.ProviderName, b.Description, b.ServiceDate,
                                     b.BilledAmount, b.SavedAmount, b.Status))
            .ToListAsync(ct);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<BillDto>> Get(int id, CancellationToken ct) =>
        await MyBills.Where(b => b.Id == id)
            .Select(b => new BillDto(b.Id, b.ProviderName, b.Description, b.ServiceDate,
                                     b.BilledAmount, b.SavedAmount, b.Status))
            .SingleOrDefaultAsync(ct) is { } bill ? bill : NotFound();

    // Fields are read as text and parsed here, so the rules and messages don't depend on the server's culture.
    [HttpPost]
    [RequestSizeLimit(MaxFileBytes + 1024 * 1024)] // backstop for the form around the file; the file itself is checked below
    public async Task<IActionResult> Upload([FromForm] string? providerName, [FromForm] string? description,
        [FromForm] string? serviceDate, [FromForm] string? billedAmount, IFormFile? file, CancellationToken ct)
    {
        if (file is { Length: > MaxFileBytes })
            return Problem(title: "The file is larger than 10 MB.", statusCode: StatusCodes.Status413PayloadTooLarge);

        var provider = Text(nameof(providerName), providerName, 200, "Enter the provider's name");
        var what = Text(nameof(description), description, 500, "Enter what the bill is for");
        var date = ServiceDate(serviceDate);
        var amount = Amount(nameof(billedAmount), billedAmount);
        var fileType = file is { Length: > 0 } ? await DetectType(file, ct) : null;
        if (fileType is null)
            ModelState.AddModelError(nameof(file), "Choose a PDF, JPEG or PNG file of up to 10 MB.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var name = Guid.NewGuid().ToString();
        await using (var content = file!.OpenReadStream())
            await files.SaveAsync(name, content, ct);

        var bill = new Bill
        {
            OwnerId = UserId,
            ProviderName = provider!,
            Description = what!,
            ServiceDate = date!.Value,
            BilledAmount = amount!.Value,
            Status = BillStatus.Uploaded,
            FileName = name,
            FileType = fileType!,
        };
        db.Bills.Add(bill);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(name, CancellationToken.None); // never a file without its bill
            throw;
        }
        return Created($"/bills/{bill.Id}", new { id = bill.Id });
    }

    [HttpGet("{id:int}/file")]
    public async Task<IActionResult> Download(int id, CancellationToken ct)
    {
        var bill = await MyBills.Where(b => b.Id == id).Select(b => new { b.FileName, b.FileType }).SingleOrDefaultAsync(ct);
        if (bill is null)
            return NotFound();
        var extension = bill.FileType switch { "image/jpeg" => "jpg", "image/png" => "png", _ => "pdf" };
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(await files.OpenAsync(bill.FileName, ct), bill.FileType, $"bill-{id}.{extension}"); // attachment
    }

    private string? Text(string field, string? value, int max, string missing)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            ModelState.AddModelError(field, $"{missing}.");
        else if (text.Length > max)
            ModelState.AddModelError(field, $"Use at most {max} characters.");
        return text;
    }

    private DateOnly? ServiceDate(string? value)
    {
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            ModelState.AddModelError("serviceDate", "Enter the date of service.");
        // Tomorrow UTC, so a user in any time zone can enter today's date.
        else if (date > DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(1))
            ModelState.AddModelError("serviceDate", "The date of service can't be in the future.");
        else
            return date;
        return null;
    }

    private decimal? Amount(string field, string? value)
    {
        if (decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && amount is > 0 and <= MaxAmount && decimal.Round(amount, 2) == amount)
            return amount;
        ModelState.AddModelError(field, "Enter an amount in dollars and cents, such as 1840.00.");
        return null;
    }

    private static async Task<string?> DetectType(IFormFile file, CancellationToken ct)
    {
        var head = new byte[BillFileType.HeaderLength];
        await using var content = file.OpenReadStream();
        var read = await content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        return BillFileType.Detect(head.AsSpan(0, read));
    }
}

public record BillDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                      decimal BilledAmount, decimal? SavedAmount, BillStatus Status);
