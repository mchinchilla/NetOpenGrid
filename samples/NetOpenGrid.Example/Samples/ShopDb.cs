using Microsoft.EntityFrameworkCore;

namespace NetOpenGrid.Example.Samples;

public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Call> Calls => Set<Call>();

    public DbSet<CallType> CallTypes => Set<CallType>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var order = modelBuilder.Entity<Order>();
        order.HasKey(o => o.Id);
        order.HasIndex(o => o.Number).IsUnique();

        var call = modelBuilder.Entity<Call>();
        call.HasKey(c => c.Id);
        call.Property(c => c.Id).ValueGeneratedNever();
        // The index the "calls" grid pages over: the tenant its query filters by, then the grid's
        // declared order (StartedAt DESC, Id DESC). Each page is a short range scan of it.
        call.HasIndex(c => new { c.Tenant, c.StartedAt, c.Id }).IsDescending(false, true, true);
        call.HasOne(c => c.CallType).WithMany().HasForeignKey(c => c.CallTypeId);

        var callType = modelBuilder.Entity<CallType>();
        callType.HasKey(t => t.Id);
        callType.Property(t => t.Id).ValueGeneratedNever();
    }
}
