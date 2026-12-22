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
public class BillsController(AppDbContext db, IBillFileStore files, TimeProvider time, IConfiguration config) : ControllerBase
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    private const decimal MaxAmount = 99_999_999.99m; // numeric(10,2)
    private const int MaxLineItems = 100;

    private Guid UserId => Guid.Parse(User.FindFirstValue("sub")!);

    // Spec decision 1: until an advocate role exists, the owner moves their own bill. Never on in a real environment.
    private bool DemoControls => bool.TryParse(config["Bills:DemoControls"], out var on) && on;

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
    public async Task<ActionResult<BillDetailDto>> Get(int id, CancellationToken ct) =>
        await MyBills.Where(b => b.Id == id)
            .Select(b => new BillDetailDto(b.Id, b.ProviderName, b.Description, b.ServiceDate,
                                           b.BilledAmount, b.SavedAmount, b.Status,
                                           db.BillLineItems.Where(i => i.BillId == b.Id).OrderBy(i => i.Id)
                                               .Select(i => new LineItemDto(i.Id, i.Description, i.Amount)).ToList(),
                                           DemoControls))
            .SingleOrDefaultAsync(ct) is { } bill ? bill : NotFound();

    // One step forward at a time; a resolved bill never changes, because `payments` bases its fee on it.
    [HttpPatch("{id:int}/status")]
    public async Task<IActionResult> MoveStatus(int id, StatusChange change, CancellationToken ct)
    {
        if (!DemoControls)
            return NotFound();
        var bill = await MyBills.Where(b => b.Id == id).Select(b => new { b.Status, b.BilledAmount }).SingleOrDefaultAsync(ct);
        if (bill is null)
            return NotFound();
        if (change.Status is not { } next)
        {
            ModelState.AddModelError("status", "Choose the next status.");
            return ValidationProblem(ModelState);
        }
        if (bill.Status == BillStatus.Resolved || next != bill.Status + 1)
            return NotTheNextStep();

        if (next == BillStatus.Reviewing && change.SavedAmount is not null)
            ModelState.AddModelError("savedAmount", "Savings can't be recorded while the bill is being reviewed.");
        else if (next == BillStatus.Resolved && change.SavedAmount is null)
            ModelState.AddModelError("savedAmount", "Enter the savings to resolve the bill.");
        else if (change.SavedAmount is { } saved && (saved < 0 || saved > bill.BilledAmount || decimal.Round(saved, 2) != saved))
            ModelState.AddModelError("savedAmount", "Savings must be in dollars and cents, from $0 up to the billed amount.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        // Only if nobody moved it since we read it: two clicks at once can't move it two steps.
        var updated = await MyBills.Where(b => b.Id == id && b.Status == bill.Status)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, next)
                .SetProperty(b => b.SavedAmount, b => change.SavedAmount ?? b.SavedAmount), ct);
        return updated == 1 ? NoContent() : NotTheNextStep();
    }

    private ObjectResult NotTheNextStep() =>
        Problem(title: "A bill moves one step at a time, and a resolved bill doesn't change.", statusCode: StatusCodes.Status409Conflict);

    // Line items can change only while the bill is `uploaded`.
    [HttpPost("{id:int}/line-items")]
    public async Task<IActionResult> AddLineItem(int id, NewLineItem item, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Locks my bill's row until commit, so the status and the 100-item limit can't change under us.
        // Plain SQL (EF would wrap a composed query); it filters by owner like MyBills.
        var status = await db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM bills WHERE id = {id} AND owner_id = {UserId} FOR UPDATE")
            .ToListAsync(ct);
        if (status is not [var current])
            return NotFound();
        if (current != "uploaded")
            return LineItemsLocked();

        var description = Text(nameof(item.Description).ToLowerInvariant(), item.Description, 500, "Enter what the charge is for");
        var amount = Amount(nameof(item.Amount).ToLowerInvariant(), item.Amount);
        if (ModelState.IsValid && await db.BillLineItems.CountAsync(i => i.BillId == id, ct) >= MaxLineItems)
            ModelState.AddModelError("lineItems", $"A bill can have at most {MaxLineItems} line items.");
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var lineItem = new BillLineItem { BillId = id, Description = description!, Amount = amount!.Value };
        db.BillLineItems.Add(lineItem);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Created($"/bills/{id}", new { id = lineItem.Id });
    }

    [HttpDelete("{id:int}/line-items/{itemId:int}")]
    public async Task<IActionResult> RemoveLineItem(int id, int itemId, CancellationToken ct)
    {
        var deleted = await db.BillLineItems
            .Where(i => i.Id == itemId && i.BillId == id && MyBills.Any(b => b.Id == id && b.Status == BillStatus.Uploaded))
            .ExecuteDeleteAsync(ct);
        if (deleted == 1)
            return NoContent();
        // Nothing deleted: say why.
        var status = await MyBills.Where(b => b.Id == id).Select(b => (BillStatus?)b.Status).SingleOrDefaultAsync(ct);
        return status is null or BillStatus.Uploaded ? NotFound() : LineItemsLocked();
    }

    private ObjectResult LineItemsLocked() =>
        Problem(title: "Line items can only change while the bill is uploaded.", statusCode: StatusCodes.Status409Conflict);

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
        var amount = Amount(nameof(billedAmount),
            decimal.TryParse(billedAmount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) ? parsed : null);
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

    private decimal? Amount(string field, decimal? amount)
    {
        if (amount is > 0 and <= MaxAmount && decimal.Round(amount.Value, 2) == amount)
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

public record StatusChange(BillStatus? Status, decimal? SavedAmount);

public record NewLineItem(string? Description, decimal? Amount);

public record LineItemDto(int Id, string Description, decimal Amount);

public record BillDetailDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                            decimal BilledAmount, decimal? SavedAmount, BillStatus Status,
                            IReadOnlyList<LineItemDto> LineItems, bool DemoControls);

public record BillDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                      decimal BilledAmount, decimal? SavedAmount, BillStatus Status);
