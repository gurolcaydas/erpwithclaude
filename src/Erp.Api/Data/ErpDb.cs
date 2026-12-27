using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Data;

public partial class ErpDb(DbContextOptions<ErpDb> options, IHttpContextAccessor? http = null) : DbContext(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<ItemRow> Items => Set<ItemRow>();
    public DbSet<ItemPicture> Pictures => Set<ItemPicture>();
    public DbSet<BomVersion> BomVersions => Set<BomVersion>();
    public DbSet<BomLineRow> BomLines => Set<BomLineRow>();
    public DbSet<WorkCenterRow> WorkCenters => Set<WorkCenterRow>();
    public DbSet<ProductionLine> Lines => Set<ProductionLine>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<JobStep> JobSteps => Set<JobStep>();
    public DbSet<WorkCenterRateRow> WorkCenterRates => Set<WorkCenterRateRow>();
    public DbSet<RoutingStepRow> RoutingSteps => Set<RoutingStepRow>();
    public DbSet<ExchangeRateRow> ExchangeRates => Set<ExchangeRateRow>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierPart> SupplierParts => Set<SupplierPart>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseRequest> PurchaseRequests => Set<PurchaseRequest>();
    public DbSet<SubcontractOrder> Subcontracts => Set<SubcontractOrder>();
    public DbSet<SalesForecast> Forecasts => Set<SalesForecast>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<SalesPrice> SalesPrices => Set<SalesPrice>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<OrderCancellation> Cancellations => Set<OrderCancellation>();
    public DbSet<Despatch> Despatches => Set<Despatch>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<CostEntry> CostEntries => Set<CostEntry>();
    public DbSet<CostShareRow> CostShares => Set<CostShareRow>();
    public DbSet<OverheadRateRow> OverheadRates => Set<OverheadRateRow>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Lot> Lots => Set<Lot>();
    public DbSet<QualityCheck> QualityChecks => Set<QualityCheck>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<CustomerReturn> Returns => Set<CustomerReturn>();
    public DbSet<ChangeEntry> Changes => Set<ChangeEntry>();
    public DbSet<SignInEntry> SignIns => Set<SignInEntry>();
    public DbSet<CustomerOrder> Orders => Set<CustomerOrder>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeePay> EmployeePay => Set<EmployeePay>();
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<StockPlace> Places => Set<StockPlace>();
    public DbSet<CountSheet> CountSheets => Set<CountSheet>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<WorkingSaturday> WorkingSaturdays => Set<WorkingSaturday>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<MaintenancePlan> MaintenancePlans => Set<MaintenancePlan>();
    public DbSet<MaintenanceJob> MaintenanceJobs => Set<MaintenanceJob>();
    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Settings> Settings => Set<Settings>();

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        c.Properties<decimal>().HavePrecision(18, 4);
        c.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        foreach (var name in (string[])["order_no", "job_no", "purchase_no", "quote_no", "payment_no", "lot_no", "inspection_no", "return_no", "maintenance_no", "ticket_no", "transfer_no", "count_no", "subcontract_no", "request_no"]) m.HasSequence<int>(name).StartsAt(1001);
        m.Entity<Department>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Department>().Property(x => x.Type).HasDefaultValue(DepartmentType.Production).HasSentinel(DepartmentType.Production);
        m.Entity<ItemRow>().HasOne(x => x.Department).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CostEntry>().HasOne(x => x.Department).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CostEntry>().HasOne(x => x.Bill).WithMany(x => x.Costs).HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<CostEntry>().HasIndex(x => x.Date);
        m.Entity<CostShareRow>().HasOne<Department>().WithMany().HasForeignKey(x => x.FromDepartmentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<CostShareRow>().HasOne<Department>().WithMany().HasForeignKey(x => x.ToDepartmentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<OverheadRateRow>().HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JobPlanLine>().HasOne<Job>().WithMany(x => x.Plan).HasForeignKey(x => x.JobId);
        m.Entity<JobPlanLine>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JobPlanLine>().HasOne<WorkCenterRow>().WithMany().HasForeignKey(x => x.WorkCenterId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JobPart>().HasOne<Job>().WithMany(x => x.Parts).HasForeignKey(x => x.JobId);
        m.Entity<JobPart>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<AppUser>().HasIndex(x => x.Email).IsUnique();
        m.Entity<ItemRow>().HasIndex(x => x.Code).IsUnique();
        m.Entity<ItemPicture>().HasKey(x => x.ItemId);
        m.Entity<ItemRow>().HasOne(x => x.Picture).WithOne().HasForeignKey<ItemPicture>(x => x.ItemId);
        m.Entity<BomVersion>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<BomVersion>().HasIndex(x => new { x.ItemId, x.Number }).IsUnique();
        m.Entity<BomLineRow>().HasOne(x => x.Version).WithMany(x => x.Lines).HasForeignKey(x => x.VersionId);
        m.Entity<BomLineRow>().HasIndex(x => new { x.VersionId, x.ComponentId }).IsUnique();
        m.Entity<Job>().HasOne<BomVersion>().WithMany().HasForeignKey(x => x.BomVersionId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<ItemRow>().HasOne<StockPlace>().WithMany().HasForeignKey(x => x.HomePlaceId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Warehouse>().Property(x => x.Id).HasIdentityOptions(startValue: 100);
        m.Entity<Warehouse>().HasData(new Warehouse { Id = 1, Code = "ANA", Name = "Ana depo", NameEn = "Main warehouse" });
        m.Entity<StockPlace>().HasIndex(x => new { x.WarehouseId, x.Code }).IsUnique();
        m.Entity<StockPlace>().Property(x => x.Id).HasIdentityOptions(startValue: 100);
        m.Entity<StockPlace>().HasData(new StockPlace { Id = StockPlace.Default, WarehouseId = 1 });
        m.Entity<StockMovement>().HasOne<StockPlace>().WithMany().HasForeignKey(x => x.PlaceId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<StockMovement>().Property(x => x.PlaceId).HasDefaultValue(StockPlace.Default);
        m.Entity<StockMovement>().HasOne<Despatch>().WithMany().HasForeignKey(x => x.DespatchId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<CountSheet>().HasIndex(x => x.Number).IsUnique();
        m.Entity<CountSheet>().HasIndex(x => x.WarehouseId, "one_open_count_per_warehouse").IsUnique().HasFilter("\"FinishedOn\" IS NULL AND \"CancelledOn\" IS NULL");
        m.Entity<CountSheet>().HasOne(x => x.Warehouse).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CountSheet>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SheetId);
        m.Entity<CountSheet>().Property(x => x.Version).IsRowVersion();
        m.Entity<CountLine>().HasOne(x => x.Place).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CountLine>().HasOne(x => x.Lot).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<RoutingStepRow>().HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JobStep>().HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<SubcontractOrder>().HasIndex(x => x.Number).IsUnique();
        m.Entity<SubcontractOrder>().HasOne(x => x.JobStep).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<SubcontractOrder>().HasOne(x => x.Supplier).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<SubcontractOrder>().Property(x => x.RateToTry).HasPrecision(18, 6);
        m.Entity<SubcontractOrder>().Property(x => x.Version).IsRowVersion();
        m.Entity<SubcontractOrder>().Ignore(x => x.Out);
        m.Entity<Bill>().HasOne<SubcontractOrder>().WithMany().HasForeignKey(x => x.SubcontractId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<PurchaseRequest>().HasIndex(x => x.Number).IsUnique();
        m.Entity<PurchaseRequest>().Property(x => x.Version).IsRowVersion();
        m.Entity<PurchaseRequest>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RequestId);
        m.Entity<PurchaseRequest>().HasMany(x => x.Offers).WithOne().HasForeignKey(x => x.RequestId);
        m.Entity<PurchaseRequest>().HasMany(x => x.Decisions).WithOne().HasForeignKey(x => x.RequestId);
        m.Entity<PurchaseRequest>().HasOne(x => x.PurchaseOrder).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<PurchaseRequestItem>().Property(x => x.For).HasColumnType("jsonb");
        m.Entity<SupplierOffer>().HasIndex(x => new { x.RequestId, x.RouteId }).IsUnique();
        m.Entity<SupplierOffer>().HasOne(x => x.Supplier).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<SupplierOffer>().HasOne<SupplierRoute>().WithMany().HasForeignKey(x => x.RouteId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<SupplierOffer>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OfferId);
        m.Entity<SupplierOfferLine>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<SalesForecast>().HasIndex(x => new { x.ItemId, x.Month }).IsUnique();
        m.Entity<SalesForecast>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Settings>().Property(x => x.ForecastLeadDays).HasDefaultValue(30);
        m.Entity<BomLineRow>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<WorkCenterRow>().HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<WorkCenterRow>().HasIndex(x => x.Code).IsUnique();
        m.Entity<ProductionLine>().HasIndex(x => x.Code).IsUnique();
        m.Entity<ProductionLine>().HasOne<WorkCenterRow>().WithMany(x => x.Lines).HasForeignKey(x => x.WorkCenterId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<ProductionLine>().Ignore(x => x.HoursPerDay);
        m.Entity<Shift>().Ignore(x => x.Hours);
        m.Entity<LineShift>().HasKey(x => new { x.LineId, x.ShiftId });
        m.Entity<LineShift>().HasOne<ProductionLine>().WithMany(x => x.Shifts).HasForeignKey(x => x.LineId);
        m.Entity<LineShift>().HasOne(x => x.Shift).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<LineDay>().HasKey(x => new { x.LineId, x.Date });
        m.Entity<LineDay>().HasOne<ProductionLine>().WithMany(x => x.Days).HasForeignKey(x => x.LineId);
        m.Entity<JobStep>().HasIndex(x => new { x.JobId, x.Sequence }).IsUnique();
        m.Entity<JobStep>().HasOne(x => x.WorkCenter).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<JobStep>().HasOne(x => x.Line).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<TimeEntry>().HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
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
        m.Entity<Customer>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Customer>().Property(x => x.Currency).HasDefaultValue("TRY");
        m.Entity<SalesPrice>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Quote>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Quote>().Property(x => x.Version).IsRowVersion();
        m.Entity<Quote>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Despatch>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Despatch>().Property(x => x.LeavesAt).HasColumnType("timestamp without time zone"); // as the clock in Türkiye shows it
        m.Entity<Despatch>().HasOne(x => x.Order).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Despatch>().Property(x => x.Version).IsRowVersion();
        m.Entity<Invoice>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Invoice>().HasIndex(x => x.DespatchId, "one_invoice_per_delivery").IsUnique().HasFilter("\"Status\" <> 'Cancelled'");
        m.Entity<Invoice>().HasOne<Despatch>().WithMany().HasForeignKey(x => x.DespatchId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Invoice>().HasIndex(x => x.CancellationId, "one_invoice_per_cancellation").IsUnique().HasFilter("\"Status\" <> 'Cancelled'");
        m.Entity<Invoice>().HasOne<OrderCancellation>().WithMany().HasForeignKey(x => x.CancellationId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<OrderCancellation>().HasOne(x => x.Order).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<OrderCancellation>().HasMany(x => x.Charges).WithOne().HasForeignKey(x => x.CancellationId);
        m.Entity<BoughtForOrder>().HasKey(x => new { x.LineId, x.OrderId });
        m.Entity<BoughtForOrder>().HasOne<PurchaseOrderLine>().WithMany(x => x.Orders).HasForeignKey(x => x.LineId);
        m.Entity<BoughtForOrder>().HasOne<CustomerOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Invoice>().HasOne(x => x.Order).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Invoice>().Property(x => x.Version).IsRowVersion();
        m.Entity<Invoice>().Property(x => x.ExchangeRate).HasPrecision(18, 6);
        m.Entity<Bill>().HasIndex(x => new { x.SupplierId, x.Number }).IsUnique().HasFilter("\"CancelledOn\" IS NULL");
        m.Entity<Bill>().HasOne(x => x.Supplier).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Bill>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Bill>().HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Bill>().Property(x => x.Version).IsRowVersion();
        m.Entity<Bill>().ToTable(t => t.HasCheckConstraint("one_party", "num_nonnulls(\"CustomerId\", \"SupplierId\") = 1"));
        m.Entity<Payment>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Payment>().HasOne(x => x.Supplier).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Payment>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Payment>().Property(x => x.Version).IsRowVersion();
        m.Entity<Payment>().ToTable(t => t.HasCheckConstraint("one_party", "num_nonnulls(\"CustomerId\", \"SupplierId\") = 1 AND \"Amount\" > 0"));
        m.Entity<PaymentUse>().HasOne<Payment>().WithMany(x => x.Uses).HasForeignKey(x => x.PaymentId);
        m.Entity<PaymentUse>().HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<PaymentUse>().HasOne<Bill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<PaymentUse>().ToTable(t => t.HasCheckConstraint("one_document", "num_nonnulls(\"InvoiceId\", \"BillId\") = 1 AND \"Amount\" > 0 AND \"Taken\" > 0"));
        m.Entity<DocumentCounter>().HasKey(x => new { x.Series, x.Year });
        m.Entity<ChangeEntry>().Property(x => x.Fields).HasColumnType("jsonb");
        m.Entity<ChangeEntry>().HasIndex(x => new { x.Entity, x.EntityId });
        m.Entity<Settings>().Ignore(x => x.Address);
        m.Entity<CustomerOrder>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CustomerOrder>().HasOne<Quote>().WithMany().HasForeignKey(x => x.QuoteId).OnDelete(DeleteBehavior.Restrict);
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
        m.Entity<StockMovement>().HasOne<Lot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<StockMovement>().HasIndex(x => x.Reference);
        m.Entity<Lot>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Lot>().HasIndex(x => x.Source);
        m.Entity<Lot>().HasOne(x => x.Item).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<QualityCheck>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId);
        m.Entity<Inspection>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Inspection>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Inspection>().HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Inspection>().Property(x => x.Version).IsRowVersion();
        m.Entity<InspectionLot>().HasKey(x => new { x.InspectionId, x.LotId });
        m.Entity<InspectionLot>().HasOne(x => x.Lot).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CustomerReturn>().HasIndex(x => x.Number).IsUnique();
        m.Entity<CustomerReturn>().HasOne(x => x.Order).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<CustomerReturn>().HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<CustomerReturn>().Property(x => x.Version).IsRowVersion();
        m.Entity<Machine>().HasIndex(x => x.Code).IsUnique();
        m.Entity<Machine>().HasOne(x => x.Line).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<MaintenancePlan>().HasOne(x => x.Machine).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<MaintenanceJob>().HasIndex(x => x.Number).IsUnique();
        m.Entity<MaintenanceJob>().HasIndex(x => x.PlanId, "one_open_job_per_plan").IsUnique().HasFilter("\"Status\" = 'Open'");
        m.Entity<MaintenanceJob>().HasOne(x => x.Machine).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<MaintenanceJob>().HasOne<MaintenancePlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<MaintenanceJob>().Property(x => x.Version).IsRowVersion();
        m.Entity<MaintenancePart>().HasOne<ItemRow>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<LedgerAccount>().HasIndex(x => x.Code).IsUnique();
        // Our own accounts start above the codes used as ids of the uniform chart.
        m.Entity<LedgerAccount>().Property(x => x.Id).HasIdentityOptions(startValue: 1000);
        m.Entity<LedgerAccount>().HasData(ChartOfAccounts.Start);
        m.Entity<JournalEntry>().HasIndex(x => x.Number).IsUnique();
        m.Entity<JournalEntry>().HasIndex(x => x.ReversesId).IsUnique();
        m.Entity<JournalEntry>().HasIndex(x => x.Source);
        m.Entity<JournalEntry>().HasOne<JournalEntry>().WithMany().HasForeignKey(x => x.ReversesId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JournalEntry>().HasMany(x => x.Lines).WithOne(x => x.Entry).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JournalLine>().HasOne(x => x.Account).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<JournalLine>().HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<JournalLine>().HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Bill>().HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Contact>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Activity>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Activity>().HasOne(x => x.Contact).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Activity>().HasOne(x => x.Assignee).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().HasIndex(x => x.Number).IsUnique();
        m.Entity<Ticket>().HasOne(x => x.Customer).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().HasOne(x => x.Contact).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().HasOne(x => x.Assignee).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().HasOne(x => x.Order).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().HasOne(x => x.Lot).WithMany().OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().HasOne<CustomerReturn>().WithMany().HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Restrict);
        m.Entity<Ticket>().Property(x => x.Version).IsRowVersion();
        m.Entity<Holiday>().HasKey(x => x.Date);
        m.Entity<WorkingSaturday>().HasKey(x => x.Date);
        foreach (var fk in m.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()).Where(f => f.PrincipalEntityType.ClrType == typeof(ItemRow)))
            if (fk.DependentToPrincipal is not null) fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    public Task<int> NextNumber(string sequence) => Database.SqlQuery<int>($"SELECT nextval({sequence}::regclass)::int AS \"Value\"").SingleAsync();

    /// <summary>The next official number, such as FTR2027000000001. Must run in a transaction: the row stays locked until it ends, so no number is lost or given twice.</summary>
    public async Task<string> NextOfficialNumber(string series, int year)
    {
        var last = (await Database.SqlQuery<int>($"""
            INSERT INTO "DocumentCounter" ("Series", "Year", "Last") VALUES ({series}, {year}, 1)
            ON CONFLICT ("Series", "Year") DO UPDATE SET "Last" = "DocumentCounter"."Last" + 1 RETURNING "Last" AS "Value"
            """).ToListAsync()).Single();
        return $"{series}{year}{last:000000000}";
    }

    /// <summary>Lets one payment be settled at a time, so an invoice is not paid twice. Held until the transaction ends.</summary>
    public Task LockMoney() => Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(3)");

    /// <summary>Lets one stock change happen at a time, so two people cannot use the same parts. Held until the transaction ends.</summary>
    public Task LockStock() => Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(1)");

    /// <summary>Only one person at a time saves the production schedule.</summary>
    public Task LockSchedule() => Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4)");
}
