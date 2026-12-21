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
public class BillsController(AppDbContext db) : ControllerBase
{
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
}

public record BillDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                      decimal BilledAmount, decimal? SavedAmount, BillStatus Status);
