using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WebAPI.Data;
using WebAPI.Models;

namespace WebAPI.IntegrationTests;

public class BillConstraintTests(PostgresFixture fixture)
{
    [Theory]
    [InlineData(100.0, 150.0, "uploaded")]  // saved more than billed
    [InlineData(-1.0, null, "uploaded")]    // negative billed amount
    [InlineData(100.0, null, "paid")]       // unknown status
    public async Task Insert_ViolatingCheckConstraint_IsRejectedByPostgres(double billed, double? saved, string status)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var billedAmount = (decimal)billed;
        var savedAmount = (decimal?)saved;

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO bills (provider_name, description, service_date, billed_amount, saved_amount, status)
            VALUES ('Test Provider', 'Test', '2026-01-01', {billedAmount}, {savedAmount}, {status})
            """,
            TestContext.Current.CancellationToken));

        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task Insert_ValidBill_SucceedsAfterSeedData()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ct = TestContext.Current.CancellationToken;
        // Rolled back on dispose, so other tests still see only the seeded rows.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var bill = new Bill
        {
            ProviderName = "Test Provider",
            Description = "Test",
            ServiceDate = new DateOnly(2026, 1, 1),
            BilledAmount = 100m,
            SavedAmount = 100m,
            Status = BillStatus.Resolved,
        };
        db.Bills.Add(bill);
        await db.SaveChangesAsync(ct);

        Assert.True(bill.Id > 4, "new ids must not collide with the seeded ids 1-4");
        var stored = await db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM bills WHERE id = {bill.Id}")
            .SingleAsync(ct);
        Assert.Equal("resolved", stored);
    }
}
