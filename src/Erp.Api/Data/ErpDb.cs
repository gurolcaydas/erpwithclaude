using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Data;

public class ErpDb(DbContextOptions<ErpDb> options) : DbContext(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<ItemRow> Items => Set<ItemRow>();
    public DbSet<ItemPicture> Pictures => Set<ItemPicture>();
    public DbSet<BomLineRow> BomLines => Set<BomLineRow>();
    public DbSet<WorkCenterRow> WorkCenters => Set<WorkCenterRow>();
    public DbSet<WorkCenterRateRow> WorkCenterRates => Set<WorkCenterRateRow>();
    public DbSet<RoutingStepRow> RoutingSteps => Set<RoutingStepRow>();
    public DbSet<ExchangeRateRow> ExchangeRates => Set<ExchangeRateRow>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierPart> SupplierParts => Set<SupplierPart>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<CustomerOrder> Orders => Set<CustomerOrder>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeePay> EmployeePay => Set<EmployeePay>();
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<WorkingSaturday> WorkingSaturdays => Set<WorkingSaturday>();
    public DbSet<Settings> Settings => Set<Settings>();

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        c.Properties<decimal>().HavePrecision(18, 4);
        c.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        foreach (var name in (string[])["order_no", "job_no", "purchase_no"]) m.HasSequence<int>(name).StartsAt(1001);
        m.Entity<Department>().HasIndex(x => x.Code).IsUnique();
        m.Entity<AppUser>().HasIndex(x => x.Email).IsUnique();
        m.Entity<ItemRow>().HasIndex(x => x.Code).IsUnique();
        m.Entity<ItemPicture>().HasKey(x => x.ItemId);
        m.Entity<ItemRow>().HasOne(x => x.Picture).WithOne().HasForeignKey<ItemPicture>(x => x.ItemId);
        m.Entity<BomLineRow>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<BomLineRow>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<WorkCenterRow>().HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<WorkCenterRateRow>().HasOne<WorkCenterRow>().WithMany().HasForeignKey(x => x.WorkCenterId);
        m.Entity<RoutingStepRow>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId);
        m.Entity<RoutingStepRow>().HasOne<WorkCenterRow>().WithMany().HasForeignKey(x => x.WorkCenterId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Supplier>().HasIndex(x => x.Code).IsUnique();
        m.Entity<SupplierPart>().HasIndex(x => new { x.ItemId, x.SupplierId }).IsUnique();
        m.Entity<SupplierPart>().HasIndex(x => x.ItemId, "one_preferred_supplier_per_item").IsUnique().HasFilter("\"Preferred\"");
        m.Entity<SupplierPart>().HasOne<SupplierRoute>().WithMany().HasForeignKey(x => x.PreferredRouteId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<PurchaseOrder>().HasIndex(x => x.Number).IsUnique();
        m.Entity<PurchaseOrder>().HasOne(x => x.Supplier).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Shipment>().HasOne(x => x.Line).WithMany(x => x.Shipments).HasForeignKey(x => x.PurchaseOrderLineId);
        m.Entity<Shipment>().HasIndex(x => x.Reference).IsUnique();
        m.Entity<Shipment>().Property(x => x.Version).IsRowVersion();
        m.Entity<CustomerOrder>().HasIndex(x => x.Number).IsUnique();
        m.Entity<CustomerOrder>().Property(x => x.Version).IsRowVersion();
        m.Entity<Job>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Job>().Property(x => x.Version).IsRowVersion();
        m.Entity<Employee>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Employee>().HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<EmployeePay>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId);
        m.Entity<TimeEntry>().HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<TimeEntry>().HasOne<WorkCenterRow>().WithMany().HasForeignKey(x => x.WorkCenterId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<StockMovement>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Holiday>().HasKey(x => x.Date);
        m.Entity<WorkingSaturday>().HasKey(x => x.Date);
        foreach (var fk in m.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()).Where(f => f.PrincipalEntityType.ClrType == typeof(ItemRow)))
            if (fk.DependentToPrincipal is not null) fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    public Task<int> NextNumber(string sequence) => Database.SqlQuery<int>($"SELECT nextval({sequence}::regclass)::int AS \"Value\"").SingleAsync();

    /// <summary>Lets one stock change happen at a time, so two people cannot use the same parts. Held until the transaction ends.</summary>
    public Task LockStock() => Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(1)");
}
