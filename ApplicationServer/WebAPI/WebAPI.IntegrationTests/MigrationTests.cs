using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WebAPI.Data;

namespace WebAPI.IntegrationTests;

// Each test migrates its own database in the shared container, starting from before bills had owners.
public class MigrationTests(PostgresFixture fixture)
{
    private const string BeforeOwners = "20261209222549_AddMfa";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AppDbContext NewDatabase() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(fixture.ConnectionString($"migrate_{Guid.NewGuid():N}"))
        .UseSnakeCaseNamingConvention().Options);

    private static Task<int> CountBills(AppDbContext db) =>
        db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM bills").SingleAsync(Ct);

    [Fact]
    public async Task TheSeededDemoBills_AreRemoved()
    {
        await using var db = NewDatabase();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeOwners, Ct);
        Assert.Equal(4, await CountBills(db));

        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal(0, await CountBills(db));
        await db.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task AnyOtherOwnerlessBill_StopsTheMigration_AndIsKept()
    {
        await using var db = NewDatabase();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeOwners, Ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO bills (provider_name, description, service_date, billed_amount, status)
            VALUES ('Someone', 'Real', '2026-01-01', 10, 'uploaded')
            """, Ct);

        await Assert.ThrowsAnyAsync<Exception>(() => migrator.MigrateAsync(cancellationToken: Ct));

        Assert.Equal(5, await CountBills(db)); // the migration's transaction rolled back, seeds included
        Assert.DoesNotContain((await db.Database.GetAppliedMigrationsAsync(Ct)), m => m.EndsWith("_AddBillOwnersAndLineItems"));
        await db.Database.EnsureDeletedAsync(Ct);
    }
}
