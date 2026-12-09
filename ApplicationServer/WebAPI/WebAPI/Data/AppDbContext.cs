using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using WebAPI.Models;

namespace WebAPI.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<MfaChallenge> MfaChallenges => Set<MfaChallenge>();
    public DbSet<TrustedDevice> TrustedDevices => Set<TrustedDevice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Identity names its tables explicitly ("AspNetUsers"), which the snake_case convention
        // leaves alone; rename them so every table is queryable without quotes (asp_net_users, ...).
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
            if (entity.GetTableName() is { } name && name.StartsWith("AspNet"))
                entity.SetTableName(Regex.Replace(name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());

        // Identity checks email uniqueness only in code; make the database enforce it too (races).
        modelBuilder.Entity<AppUser>().HasIndex(u => u.NormalizedEmail).IsUnique();

        // Required FK → indexed, and deleting a user deletes their sessions.
        modelBuilder.Entity<UserSession>().HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId);
        modelBuilder.Entity<MfaChallenge>().HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId);
        modelBuilder.Entity<TrustedDevice>().HasOne<AppUser>().WithMany().HasForeignKey(d => d.UserId);

        var bill = modelBuilder.Entity<Bill>();

        bill.ToTable(t =>
        {
            t.HasCheckConstraint("ck_bills_billed_amount", "billed_amount >= 0");
            t.HasCheckConstraint("ck_bills_saved_amount", "saved_amount BETWEEN 0 AND billed_amount");
            t.HasCheckConstraint("ck_bills_status", "status IN ('uploaded', 'reviewing', 'negotiating', 'resolved')");
        });

        // Seed rows use explicit ids 1-4, which don't advance the identity; start above them.
        bill.Property(b => b.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 100);
        bill.Property(b => b.BilledAmount).HasPrecision(10, 2);
        bill.Property(b => b.SavedAmount).HasPrecision(10, 2);
        bill.Property(b => b.Status).HasConversion(
            s => s.ToString().ToLowerInvariant(),
            s => Enum.Parse<BillStatus>(s, true));
        bill.Property(b => b.CreatedAt).HasDefaultValueSql("now()");

        // Fictional demo data, one bill per status.
        var seededAt = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        bill.HasData(
            new Bill { Id = 1, ProviderName = "Northgate Imaging", Description = "MRI, left knee", ServiceDate = new DateOnly(2026, 10, 2), BilledAmount = 1840.00m, SavedAmount = 612.50m, Status = BillStatus.Negotiating, CreatedAt = seededAt },
            new Bill { Id = 2, ProviderName = "Lakeside Medical Center", Description = "Emergency room visit", ServiceDate = new DateOnly(2026, 9, 14), BilledAmount = 3275.40m, SavedAmount = 1210.00m, Status = BillStatus.Resolved, CreatedAt = seededAt },
            new Bill { Id = 3, ProviderName = "Brookfield Family Clinic", Description = "Annual physical and lab work", ServiceDate = new DateOnly(2026, 11, 5), BilledAmount = 420.00m, SavedAmount = null, Status = BillStatus.Uploaded, CreatedAt = seededAt },
            new Bill { Id = 4, ProviderName = "Summit Urgent Care", Description = "Urgent care visit, sprained wrist", ServiceDate = new DateOnly(2026, 10, 21), BilledAmount = 685.00m, SavedAmount = null, Status = BillStatus.Reviewing, CreatedAt = seededAt });
    }
}
