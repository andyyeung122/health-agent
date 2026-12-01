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
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BillDto>>> Get(CancellationToken ct) =>
        await db.Bills
            .OrderByDescending(b => b.ServiceDate)
            .Select(b => new BillDto(b.Id, b.ProviderName, b.Description, b.ServiceDate,
                                     b.BilledAmount, b.SavedAmount, b.Status))
            .ToListAsync(ct);
}

public record BillDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                      decimal BilledAmount, decimal? SavedAmount, BillStatus Status);
