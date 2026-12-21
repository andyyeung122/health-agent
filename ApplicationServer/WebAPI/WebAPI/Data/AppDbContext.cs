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
    public DbSet<BillLineItem> BillLineItems => Set<BillLineItem>();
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
        modelBuilder.Entity<Bill>().HasOne<AppUser>().WithMany().HasForeignKey(b => b.OwnerId);
        modelBuilder.Entity<BillLineItem>().HasOne<Bill>().WithMany().HasForeignKey(i => i.BillId);

        var bill = modelBuilder.Entity<Bill>();

        bill.ToTable(t =>
        {
            t.HasCheckConstraint("ck_bills_billed_amount", "billed_amount >= 0");
            t.HasCheckConstraint("ck_bills_saved_amount", "saved_amount BETWEEN 0 AND billed_amount");
            t.HasCheckConstraint("ck_bills_status", "status IN ('uploaded', 'reviewing', 'negotiating', 'resolved')");
            t.HasCheckConstraint("ck_bills_file_type", "file_type IN ('application/pdf', 'image/jpeg', 'image/png')");
        });

        // The removed demo rows used ids 1-4; ids keep starting above them.
        bill.Property(b => b.Id).UseIdentityByDefaultColumn().HasIdentityOptions(startValue: 100);
        bill.Property(b => b.BilledAmount).HasPrecision(10, 2);
        bill.Property(b => b.SavedAmount).HasPrecision(10, 2);
        bill.Property(b => b.Status).HasConversion(
            s => s.ToString().ToLowerInvariant(),
            s => Enum.Parse<BillStatus>(s, true));
        bill.Property(b => b.CreatedAt).HasDefaultValueSql("now()");

        var lineItem = modelBuilder.Entity<BillLineItem>();
        lineItem.ToTable(t => t.HasCheckConstraint("ck_bill_line_items_amount", "amount > 0"));
        lineItem.Property(i => i.Amount).HasPrecision(10, 2);
    }
}
