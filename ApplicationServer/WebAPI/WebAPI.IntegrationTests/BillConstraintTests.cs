using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WebAPI.Data;

namespace WebAPI.IntegrationTests;

public class BillConstraintTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<PostgresException> Rejected(FormattableString sql)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(sql, Ct));
    }

    [Theory]
    [InlineData(100.0, 150.0, "uploaded", "application/pdf")]  // saved more than billed
    [InlineData(-1.0, null, "uploaded", "application/pdf")]    // negative billed amount
    [InlineData(100.0, null, "paid", "application/pdf")]       // unknown status
    [InlineData(100.0, null, "uploaded", "text/html")]         // unknown file type
    public async Task Insert_ViolatingCheckConstraint_IsRejectedByPostgres(double billed, double? saved, string status, string fileType)
    {
        var owner = await fixture.UserId(await fixture.CreateUser());
        var billedAmount = (decimal)billed;
        var savedAmount = (decimal?)saved;

        var ex = await Rejected($"""
            INSERT INTO bills (owner_id, provider_name, description, service_date, billed_amount, saved_amount, status, file_name, file_type)
            VALUES ({owner}, 'Test Provider', 'Test', '2026-01-01', {billedAmount}, {savedAmount}, {status}, 'x', {fileType})
            """);

        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task Insert_WithoutOwner_IsRejected()
    {
        var ex = await Rejected($"""
            INSERT INTO bills (provider_name, description, service_date, billed_amount, status, file_name, file_type)
            VALUES ('Test Provider', 'Test', '2026-01-01', 100, 'uploaded', 'x', 'application/pdf')
            """);

        Assert.Equal(PostgresErrorCodes.NotNullViolation, ex.SqlState);
    }

    [Fact]
    public async Task LineItem_WithZeroAmount_IsRejected()
    {
        var bill = await fixture.AddBill(await fixture.CreateUser(), new DateOnly(2026, 1, 1));

        var ex = await Rejected($"INSERT INTO bill_line_items (bill_id, description, amount) VALUES ({bill}, 'MRI', 0)");

        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task DeletingAUser_DeletesTheirBillsAndLineItems()
    {
        var email = await fixture.CreateUser();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 1, 1), lineItems: 2);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Bills.CountAsync(b => b.Id == bill, Ct)); // ids start at 100: no clash with the old seeds
        Assert.True(bill >= 100);

        await db.Users.Where(u => u.Email == email).ExecuteDeleteAsync(Ct);

        Assert.Equal(0, await db.Bills.CountAsync(b => b.Id == bill, Ct));
        Assert.Equal(0, await db.BillLineItems.CountAsync(i => i.BillId == bill, Ct));
    }
}
