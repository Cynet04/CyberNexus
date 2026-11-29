using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CyberNexus.Server.Data;

public class CyberNexusDb(DbContextOptions<CyberNexusDb> options) : DbContext(options)
{
    public DbSet<Computer> Computers => Set<Computer>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Admin> Admins => Set<Admin>();
    public DbSet<BlockRule> BlockRules => Set<BlockRule>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<DateTime?>().HaveConversion<NullableUtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Computer>().HasIndex(c => c.MacAddress).IsUnique();
        model.Entity<Admin>().HasIndex(a => a.Username).IsUnique();
        model.Entity<BlockRule>().HasIndex(r => new { r.Kind, r.Value }).IsUnique();
        model.Entity<Session>().HasIndex(s => s.StartedAt);
        model.Entity<Session>().HasOne(s => s.Payment).WithOne(p => p.Session).HasForeignKey<Payment>(p => p.SessionId);
        model.Entity<Payment>().HasOne(p => p.Customer).WithMany(c => c.Payments).OnDelete(DeleteBehavior.Restrict);
    }

    public sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public sealed class NullableUtcConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? v.Value.ToUniversalTime() : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
