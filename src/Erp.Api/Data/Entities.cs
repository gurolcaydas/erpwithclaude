using Erp.Core;

namespace Erp.Api.Data;

public class Department { public int Id { get; set; } public required string Code { get; set; } public required string Name { get; set; } public required string NameEn { get; set; } }

public class AppUser
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public required string Name { get; set; }
    public string PasswordHash { get; set; } = "";
    public Role Role { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>Anything that is stocked: materials, bought parts, sub-assemblies such as wheels, and finished products.</summary>
public class ItemRow
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public ItemType Type { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string StockUnit { get; set; } = "adet";
    public bool WholeUnits { get; set; } = true;
    public string PurchaseUnit { get; set; } = "adet";
    public decimal PurchaseToStock { get; set; } = 1;
    public decimal WeightKg { get; set; }
    public int InboundDays { get; set; }
    public decimal JobLotSize { get; set; }
    public decimal SafetyStock { get; set; }
    public ItemPicture? Picture { get; set; }
}

public class ItemPicture { public int ItemId { get; set; } public required byte[] Content { get; set; } public required string ContentType { get; set; } }

/// <summary>Never changed once used: an edit closes this line and opens a new one.</summary>
public class BomLineRow
{
    public int Id { get; set; }
    public int ParentId { get; set; }
    public int ComponentId { get; set; }
    public decimal Quantity { get; set; }
    public decimal ScrapPct { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

public class WorkCenterRow
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public int DepartmentId { get; set; }
    public decimal HoursPerDay { get; set; }
}

public class WorkCenterRateRow
{
    public int Id { get; set; }
    public int WorkCenterId { get; set; }
    public decimal LabourPerHourTry { get; set; }
    public decimal MachinePerHourTry { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

public class RoutingStepRow
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int Sequence { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public int? WorkCenterId { get; set; }
    public decimal SetupHours { get; set; }
    public decimal RunHoursPerUnit { get; set; }
    public decimal SubcontractPriceTry { get; set; }
    public int SubcontractDays { get; set; }
}

public class ExchangeRateRow { public int Id { get; set; } public required string Currency { get; set; } public decimal RateToTry { get; set; } public DateOnly ValidFrom { get; set; } public DateOnly? ValidTo { get; set; } }

public class Supplier
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string City { get; set; }
    public required string Country { get; set; }
    public string Email { get; set; } = "";
    public List<SupplierRoute> Routes { get; set; } = [];
}

/// <summary>One way goods travel from a supplier to us, with its time and cost.</summary>
public class SupplierRoute
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public TransportMode Mode { get; set; }
    public Incoterm Terms { get; set; }
    public int TransitDays { get; set; }
    public int CustomsDays { get; set; }
    public string Currency { get; set; } = "TRY";
    public decimal OriginCharges { get; set; }
    public decimal FreightPerKg { get; set; }
    public decimal ForwardingFee { get; set; }
    public decimal InsurancePct { get; set; }
    public decimal CustomsFeeTry { get; set; }
}

/// <summary>An item as sold by one supplier, with that supplier's own code and price list.</summary>
public class SupplierPart
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public required string SupplierItemCode { get; set; }
    public int LeadTimeDays { get; set; }
    public decimal MinOrderQty { get; set; }
    public decimal LotSize { get; set; }
    public decimal DutyPct { get; set; }
    public decimal ImportVatPct { get; set; }
    /// <summary>The plan buys through this supplier and route. One per item.</summary>
    public bool Preferred { get; set; }
    public int PreferredRouteId { get; set; }
    public List<SupplierPrice> Prices { get; set; } = [];
}

public class SupplierPrice
{
    public int Id { get; set; }
    public int SupplierPartId { get; set; }
    public decimal MinQuantity { get; set; }
    public decimal Price { get; set; }
    public required string Currency { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

public class PurchaseOrder
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public TransportMode Mode { get; set; }
    public Incoterm Terms { get; set; }
    public DateOnly OrderDate { get; set; }
    public required string CreatedBy { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = [];
}

public class PurchaseOrderLine
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public required string SupplierItemCode { get; set; }
    /// <summary>In stock units.</summary>
    public decimal Quantity { get; set; }
    /// <summary>For one purchase unit, agreed when the order was made.</summary>
    public decimal UnitPrice { get; set; }
    public required string Currency { get; set; }
    /// <summary>Orders or stock this was bought for, at the time of ordering.</summary>
    public string BoughtFor { get; set; } = "";
    public List<Shipment> Shipments { get; set; } = [];
}

public class Shipment
{
    public int Id { get; set; }
    public int PurchaseOrderLineId { get; set; }
    public PurchaseOrderLine? Line { get; set; }
    public required string Reference { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public DateOnly? Etd { get; set; }
    /// <summary>First date the supplier confirmed. Never changes, so lateness can be measured.</summary>
    public DateOnly ConfirmedEta { get; set; }
    public DateOnly Eta { get; set; }
    public DateOnly? ArrivedOn { get; set; }
    public int CustomsDays { get; set; }
    public decimal ExtraCostTry { get; set; }
    public uint Version { get; set; }
    public List<EtaChange> Changes { get; set; } = [];
}

public class EtaChange
{
    public int Id { get; set; }
    public int ShipmentId { get; set; }
    public DateOnly OldEta { get; set; }
    public DateOnly NewEta { get; set; }
    public decimal ExtraCostTry { get; set; }
    public string Reason { get; set; } = "";
    public required string ChangedBy { get; set; }
    public DateTime ChangedAt { get; set; }
}

public class CustomerOrder
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public required string Customer { get; set; }
    public required string Country { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public required string Currency { get; set; }
    public DateOnly RequestedDate { get; set; }
    public DateOnly PromisedDate { get; set; }
    public DateOnly? DeliveredOn { get; set; }
    public int DeliveryDays { get; set; }
    public decimal PenaltyPctPerDay { get; set; }
    public decimal PenaltyCapPct { get; set; }
    public Incoterm Terms { get; set; }
    public decimal OriginCharges { get; set; }
    public decimal Freight { get; set; }
    public decimal Insurance { get; set; }
    public decimal ImportDutyPct { get; set; }
    public decimal ImportFees { get; set; }
    public uint Version { get; set; }
}

public enum JobStatus { Released, Completed }

public class Job
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public decimal Quantity { get; set; }
    public DateOnly PlannedStart { get; set; }
    public DateOnly PlannedFinish { get; set; }
    public string MadeFor { get; set; } = "";
    public JobStatus Status { get; set; }
    public decimal CompletedQuantity { get; set; }
    public DateOnly? CompletedOn { get; set; }
    /// <summary>Cost of the components taken from stock, fixed at completion.</summary>
    public decimal MaterialCostTry { get; set; }
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    public List<TimeEntry> Times { get; set; } = [];
}

public class Employee { public int Id { get; set; } public required string Code { get; set; } public required string Name { get; set; } public int DepartmentId { get; set; } }

public class EmployeePay
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public decimal MonthlyCostTry { get; set; }
    public decimal WorkedHoursPerMonth { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

public class TimeEntry
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int EmployeeId { get; set; }
    public int WorkCenterId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Hours { get; set; }
    public bool Overtime { get; set; }
    public required string EnteredBy { get; set; }
}

/// <summary>Stock is the sum of these. The database refuses updates and deletes; a mistake is corrected with a new entry.</summary>
public class StockMovement
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public decimal Quantity { get; set; }
    public required string Reason { get; set; }
    public string Reference { get; set; } = "";
    public required string CreatedBy { get; set; }
    public DateTime At { get; set; }
}

public class Holiday { public DateOnly Date { get; set; } public required string Name { get; set; } }
public class WorkingSaturday { public DateOnly Date { get; set; } }
public class Settings { public int Id { get; set; } public required string CompanyName { get; set; } public string CompanyAddress { get; set; } = ""; public decimal OverheadPct { get; set; } public decimal OvertimePct { get; set; } }
