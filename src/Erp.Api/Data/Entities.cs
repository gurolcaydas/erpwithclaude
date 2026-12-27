using Erp.Core;

namespace Erp.Api.Data;

/// <summary>Production makes the products. Support works for production, and its costs reach the products through it. Management costs stay out of product costs.</summary>
public enum DepartmentType { Production, Support, Management }

/// <summary>A part of the company, and the place where costs are collected.</summary>
public class Department
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public DepartmentType Type { get; set; }

    /// <summary>The usual support and management departments. Every factory can change them.</summary>
    public static Department[] Offices() =>
    [
        new() { Code = "WARE", Name = "Depo", NameEn = "Warehouse", Type = DepartmentType.Support },
        new() { Code = "QUAL", Name = "Kalite", NameEn = "Quality", Type = DepartmentType.Support },
        new() { Code = "MAINT", Name = "Bakım", NameEn = "Maintenance", Type = DepartmentType.Support },
        new() { Code = "PLAN", Name = "Planlama", NameEn = "Planning", Type = DepartmentType.Support },
        new() { Code = "PURCH", Name = "Satın Alma", NameEn = "Purchasing", Type = DepartmentType.Support },
        new() { Code = "SALES", Name = "Satış", NameEn = "Sales", Type = DepartmentType.Management },
        new() { Code = "FIN", Name = "Finans", NameEn = "Finance", Type = DepartmentType.Management },
        new() { Code = "HR", Name = "İnsan Kaynakları", NameEn = "Human resources", Type = DepartmentType.Management },
        new() { Code = "MGMT", Name = "Genel Yönetim", NameEn = "General management", Type = DepartmentType.Management },
    ];
}

public class AppUser
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public required string Name { get; set; }
    public string PasswordHash { get; set; } = "";
    public Role Role { get; set; }
    /// <summary>Purchases up to this amount can be approved by this person. Zero means none. An administrator has no limit.</summary>
    public decimal ApprovalLimitTry { get; set; }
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
    /// <summary>KDV when we sell it.</summary>
    public decimal VatPct { get; set; } = 20;
    /// <summary>12-digit customs code (GTİP). Needed on export invoices.</summary>
    public string CustomsCode { get; set; } = "";
    /// <summary>A code already printed on the goods, such as an EAN. Our own labels carry the item code.</summary>
    public string Barcode { get; set; } = "";
    public Tracking Tracking { get; set; }
    /// <summary>Received and finished goods wait for a quality check before they can be used.</summary>
    public bool Inspect { get; set; }
    /// <summary>The shelf it normally lies on. New goods go there unless a person says otherwise.</summary>
    public int? HomePlaceId { get; set; }
    public bool Active { get; set; } = true;
    public ItemPicture? Picture { get; set; }
}

public class ItemPicture { public int ItemId { get; set; } public required byte[] Content { get; set; } public required string ContentType { get; set; } }

/// <summary>
/// The complete parts list of a product from one day on, until the next version starts. Never changed once it was in use: an edit makes a new version.
/// </summary>
public class BomVersion
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    /// <summary>1, 2, 3 for each product.</summary>
    public int Number { get; set; }
    public DateOnly ValidFrom { get; set; }
    /// <summary>What changed and why.</summary>
    public string Note { get; set; } = "";
    public required string CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<BomLineRow> Lines { get; set; } = [];
}

public class BomLineRow
{
    public int Id { get; set; }
    public int VersionId { get; set; }
    public BomVersion? Version { get; set; }
    public int ComponentId { get; set; }
    public decimal Quantity { get; set; }
    public decimal ScrapPct { get; set; }
}

public class WorkCenterRow
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public int DepartmentId { get; set; }
    public List<ProductionLine> Lines { get; set; } = [];
}

/// <summary>One line or station group of a work centre. Add as many as the factory has.</summary>
public class ProductionLine
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public int WorkCenterId { get; set; }
    /// <summary>Teams or stations working side by side. Two double the hours of every shift.</summary>
    public decimal Stations { get; set; } = 1;
    public bool Active { get; set; } = true;
    public List<LineShift> Shifts { get; set; } = [];
    public List<LineDay> Days { get; set; } = [];

    public decimal HoursPerDay => Stations * Shifts.Sum(s => s.Shift!.Hours);
}

public class LineShift { public int LineId { get; set; } public int ShiftId { get; set; } public Shift? Shift { get; set; } }

/// <summary>A working shift, such as 08:00 to 16:30 with a 30-minute break.</summary>
public class Shift
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public TimeOnly Start { get; set; }
    /// <summary>Earlier than the start when the shift ends the next day.</summary>
    public TimeOnly End { get; set; }
    public int BreakMinutes { get; set; }
    /// <summary>Added to the wage, for example for night work.</summary>
    public decimal ExtraPayPct { get; set; }
    public bool Active { get; set; } = true;

    public decimal Hours => (decimal)(End - Start).TotalMinutes / 60 - BreakMinutes / 60m;
}

/// <summary>A day on which one line does not follow the factory calendar. Zero hours means closed.</summary>
public class LineDay { public int LineId { get; set; } public DateOnly Date { get; set; } public decimal Hours { get; set; } public string Note { get; set; } = ""; }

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
    /// <summary>The subcontractor who normally does this step.</summary>
    public int? SupplierId { get; set; }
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
    /// <summary>Days we normally have to pay a bill.</summary>
    public int PaymentDays { get; set; } = 30;
    public bool Active { get; set; } = true;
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

/// <summary>Open: quotes are collected. Waiting: one quote was chosen and somebody with a high enough limit has to approve it.</summary>
public enum RequestStatus { Open, Waiting, Approved, Ordered, Cancelled }

/// <summary>Somebody needs something. Suppliers are asked for quotes, one quote is chosen and approved, and it becomes a purchase order.</summary>
public class PurchaseRequest
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public RequestStatus Status { get; set; }
    public DateOnly CreatedOn { get; set; }
    public DateOnly? NeededBy { get; set; }
    public string Reason { get; set; } = "";
    public required string CreatedBy { get; set; }
    /// <summary>The chosen quote.</summary>
    public int? OfferId { get; set; }
    public int? PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }
    public uint Version { get; set; }
    public List<PurchaseRequestItem> Lines { get; set; } = [];
    public List<SupplierOffer> Offers { get; set; } = [];
    public List<PurchaseDecision> Decisions { get; set; } = [];
}

public class PurchaseRequestItem
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    /// <summary>In stock units.</summary>
    public decimal Quantity { get; set; }
    /// <summary>JSON list of the customer orders it is for. They are linked to the purchase order later.</summary>
    public string For { get; set; } = "[]";
}

/// <summary>What one supplier quoted for a purchase request, for one way of transport.</summary>
public class SupplierOffer
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public int RouteId { get; set; }
    public required string Currency { get; set; }
    /// <summary>Days until the goods leave the supplier.</summary>
    public int LeadTimeDays { get; set; }
    /// <summary>Last day the quote holds.</summary>
    public DateOnly? ValidUntil { get; set; }
    public string Note { get; set; } = "";
    public List<SupplierOfferLine> Lines { get; set; } = [];
}

public class SupplierOfferLine
{
    public int Id { get; set; }
    public int OfferId { get; set; }
    public int ItemId { get; set; }
    /// <summary>In stock units. Can be more than asked for, because of a minimum order.</summary>
    public decimal Quantity { get; set; }
    /// <summary>For one purchase unit.</summary>
    public decimal UnitPrice { get; set; }
}

public enum DecisionKind { Submitted, Approved, Rejected }

/// <summary>Who chose, approved or refused, at which amount. Kept even when the request goes back for other quotes.</summary>
public class PurchaseDecision
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public DecisionKind Kind { get; set; }
    public DateTime At { get; set; }
    public required string By { get; set; }
    /// <summary>Value of the goods on that day, before KDV and freight.</summary>
    public decimal AmountTry { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>Pieces of a job that were sent to a subcontractor (fason) for one step. They stay part of the job, so they are not in the stock.</summary>
public class SubcontractOrder
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int JobStepId { get; set; }
    public JobStep? JobStep { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>For one piece that comes back, good or not.</summary>
    public decimal UnitPrice { get; set; }
    public required string Currency { get; set; }
    /// <summary>Fixed on the day it was sent, so the job cost does not move later.</summary>
    public decimal RateToTry { get; set; } = 1;
    public DateOnly SentOn { get; set; }
    public DateOnly DueOn { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    /// <summary>Everything is back.</summary>
    public DateOnly? ClosedOn { get; set; }
    /// <summary>Came back without any work done.</summary>
    public DateOnly? CancelledOn { get; set; }
    public string Note { get; set; } = "";
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    public List<SubcontractReceipt> Receipts { get; set; } = [];

    public decimal Out => ClosedOn is null && CancelledOn is null ? Quantity - GoodQuantity - ScrapQuantity : 0;
}

public class SubcontractReceipt { public int Id { get; set; } public int SubcontractOrderId { get; set; } public DateOnly Date { get; set; } public decimal Good { get; set; } public decimal Scrap { get; set; } public required string ReceivedBy { get; set; } }

/// <summary>How many of a product we expect to sell in one month, orders included.</summary>
public class SalesForecast { public int Id { get; set; } public int ItemId { get; set; } public DateOnly Month { get; set; } public decimal Quantity { get; set; } }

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
    /// <summary>The same with quantities, so a customer who cancels can be charged for the parts bought for them.</summary>
    public List<BoughtForOrder> Orders { get; set; } = [];
    public List<Shipment> Shipments { get; set; } = [];
}

public class BoughtForOrder { public int LineId { get; set; } public int OrderId { get; set; } public decimal Quantity { get; set; } }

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
    /// <summary>The rest will not come any more.</summary>
    public DateOnly? CancelledOn { get; set; }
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

public class Customer
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    /// <summary>VKN or TCKN. For a customer abroad, their own tax number or empty.</summary>
    public string TaxNumber { get; set; } = "";
    public string TaxOffice { get; set; } = "";
    public string Street { get; set; } = "";
    public string District { get; set; } = "";
    public string City { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public required string Country { get; set; }
    /// <summary>Two letters, such as TR or DE.</summary>
    public string CountryCode { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>Registered for e-Fatura. Others in Türkiye get an e-Arşiv invoice.</summary>
    public bool EInvoiceUser { get; set; }
    /// <summary>Electronic mailbox (PK) for invoices and despatch notes.</summary>
    public string EInvoiceAlias { get; set; } = "";
    public string EDespatchAlias { get; set; } = "";
    /// <summary>Days the customer normally has to pay an invoice.</summary>
    public int PaymentDays { get; set; } = 30;
    /// <summary>New quotes and orders start in this currency.</summary>
    public string Currency { get; set; } = "TRY";
    public bool Active { get; set; } = true;
}

/// <summary>What we ask for one stock unit. Without a customer it is the general price list. An item can have a price in several currencies.</summary>
public class SalesPrice
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public decimal MinQuantity { get; set; }
    public decimal Price { get; set; }
    public required string Currency { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

public class CustomerOrder
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? QuoteId { get; set; }
    /// <summary>Day the order was entered.</summary>
    public DateOnly OrderDate { get; set; }
    public DateOnly? CancelledOn { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public required string Currency { get; set; }
    public DateOnly RequestedDate { get; set; }
    public DateOnly PromisedDate { get; set; }
    /// <summary>Shipped so far. An order can leave in several deliveries, each with its own despatch note.</summary>
    public decimal DeliveredQuantity { get; set; }
    /// <summary>Day the last part was shipped. Empty while something is still open.</summary>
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

/// <summary>All or part of an order withdrawn by the customer. The order itself keeps the quantity that is left.</summary>
public class OrderCancellation
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public CustomerOrder? Order { get; set; }
    public DateOnly Date { get; set; }
    public decimal Quantity { get; set; }
    public required string Reason { get; set; }
    public required string CreatedBy { get; set; }
    /// <summary>What the customer has to pay, in the order currency. Invoiced separately, after a check by finance.</summary>
    public List<CancellationCharge> Charges { get; set; } = [];
}

public class CancellationCharge
{
    public int Id { get; set; }
    public int CancellationId { get; set; }
    /// <summary>Empty for a charge that is not a part, such as a handling fee.</summary>
    public string Code { get; set; } = "";
    public required string Name { get; set; }
    public decimal Quantity { get; set; }
    public required string Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal VatPct { get; set; }
}

public enum QuoteStatus { Draft, Sent, Accepted, Declined }

/// <summary>An offer to a customer. Accepting it creates one order for each line.</summary>
public class Quote
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public QuoteStatus Status { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly ValidUntil { get; set; }
    public required string Currency { get; set; }
    public DateOnly DeliveryDate { get; set; }
    public int DeliveryDays { get; set; }
    public Incoterm Terms { get; set; }
    public decimal OriginCharges { get; set; }
    public decimal Freight { get; set; }
    public decimal Insurance { get; set; }
    public decimal ImportDutyPct { get; set; }
    public decimal ImportFees { get; set; }
    public string Note { get; set; } = "";
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    public List<QuoteLine> Lines { get; set; } = [];
}

public class QuoteLine
{
    public int Id { get; set; }
    public int QuoteId { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>Ready: written and numbered, not sent. Sending: handed over, answer not known yet.</summary>
public enum EDocumentStatus { Ready, Sending, Sent, Accepted, Rejected, Failed, Cancelled }

/// <summary>An official document. Once written, the database refuses any change to its number and content.</summary>
public abstract class EDocument
{
    public int Id { get; set; }
    public required string Number { get; set; }
    /// <summary>ETTN. Sending the same document twice with it creates no second document.</summary>
    public Guid Uuid { get; set; }
    public int OrderId { get; set; }
    public CustomerOrder? Order { get; set; }
    public DateTime IssuedAt { get; set; }
    public required string Xml { get; set; }
    public EDocumentStatus Status { get; set; }
    /// <summary>What the integrator or the tax office answered.</summary>
    public string StatusNote { get; set; } = "";
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
}

public class Despatch : EDocument
{
    /// <summary>How much of the order this delivery holds.</summary>
    public decimal Quantity { get; set; }
    public DateTime LeavesAt { get; set; }
    public string CarrierName { get; set; } = "";
    public string CarrierTaxNumber { get; set; } = "";
    public string DriverFirstName { get; set; } = "";
    public string DriverLastName { get; set; } = "";
    public string DriverId { get; set; } = "";
    public string Plate { get; set; } = "";
}

public class Invoice : EDocument
{
    public InvoiceKind Kind { get; set; }
    /// <summary>Set when this invoices the parts of a cancelled order instead of a delivery.</summary>
    public int? CancellationId { get; set; }
    /// <summary>The delivery it invoices. Empty for a cancellation, and for sales from before despatch notes were kept.</summary>
    public int? DespatchId { get; set; }
    public required string Currency { get; set; }
    public decimal ExchangeRate { get; set; }
    public decimal Net { get; set; }
    public decimal Vat { get; set; }
    public decimal Total { get; set; }
    public DateOnly? DueDate { get; set; }
}

/// <summary>ReturnInvoice is no money: goods went back, so the debt is lower.</summary>
public enum PaymentMethod { Transfer, Cash, Card, Cheque, Other, ReturnInvoice }

/// <summary>
/// Money owed without an invoice from this software: a supplier's bill, a customs or freight bill, or a balance from before.
/// Exactly one of customer and supplier is set. A customer's bill is what they owe us, a supplier's is what we owe them.
/// </summary>
public class Bill
{
    public int Id { get; set; }
    /// <summary>The number the supplier gave it.</summary>
    public required string Number { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public int? PurchaseOrderId { get; set; }
    /// <summary>Set when it is for work done by a subcontractor.</summary>
    public int? SubcontractId { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly DueDate { get; set; }
    public required string Currency { get; set; }
    public decimal Net { get; set; }
    public decimal Vat { get; set; }
    public decimal Total { get; set; }
    public string Note { get; set; } = "";
    /// <summary>Where the cost belongs in the ledger. Empty until finance chooses, except for a purchase order.</summary>
    public int? AccountId { get; set; }
    /// <summary>Its cost is counted elsewhere: parts, a machine, or transport that is already in the price of the parts.</summary>
    public bool NotExpense { get; set; }
    public DateOnly? CancelledOn { get; set; }
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    /// <summary>The departments that carry it.</summary>
    public List<CostEntry> Costs { get; set; } = [];
}

public enum ExpenseKind { Wages, Rent, Energy, Maintenance, Depreciation, Transport, Insurance, Office, Services, Other }

/// <summary>A cost that one department carries: its part of a bill, or an expense without a bill.</summary>
public class CostEntry
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public ExpenseKind Kind { get; set; }
    /// <summary>The date of the bill, if there is one.</summary>
    public DateOnly Date { get; set; }
    /// <summary>Without VAT, in the currency of the bill. An expense without a bill is in TRY.</summary>
    public decimal Amount { get; set; }
    public int? BillId { get; set; }
    public Bill? Bill { get; set; }
    public string Note { get; set; } = "";
    public required string CreatedBy { get; set; }
}

/// <summary>The part of a support department that a production department carries, from a date.</summary>
public class CostShareRow
{
    public int Id { get; set; }
    public int FromDepartmentId { get; set; }
    public int ToDepartmentId { get; set; }
    public decimal Pct { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

/// <summary>Overhead for one hour of work in a production department, approved by finance.</summary>
public class OverheadRateRow
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public decimal PerHourTry { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public required string ApprovedBy { get; set; }
}

/// <summary>Money that came in or went out. It only records what happened at the bank or the till.</summary>
public class Payment
{
    public int Id { get; set; }
    public required string Number { get; set; }
    /// <summary>True when money came to us. A refund to a customer is outgoing.</summary>
    public bool Incoming { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public required string Currency { get; set; }
    public PaymentMethod Method { get; set; }
    public string Reference { get; set; } = "";
    public string Note { get; set; } = "";
    public DateOnly? CancelledOn { get; set; }
    public string CancelReason { get; set; } = "";
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    public List<PaymentUse> Uses { get; set; } = [];
}

/// <summary>The part of a payment that settles one invoice or bill. What is not used stays as an advance.</summary>
public class PaymentUse
{
    public int Id { get; set; }
    public int PaymentId { get; set; }
    public int? InvoiceId { get; set; }
    public int? BillId { get; set; }
    /// <summary>Settled, in the currency of the invoice or bill.</summary>
    public decimal Amount { get; set; }
    /// <summary>Taken from the payment, in its own currency. The same as Amount when the currencies match.</summary>
    public decimal Taken { get; set; }
}

/// <summary>Last number given in one series and year. A row, not a sequence, because official numbers may have no gaps.</summary>
public class DocumentCounter { public required string Series { get; set; } public int Year { get; set; } public int Last { get; set; } }

public enum ChangeAction { Added, Changed, Deleted }

/// <summary>Who changed what. Written automatically for every record, and never changed afterwards.</summary>
public class ChangeEntry
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public required string By { get; set; }
    public ChangeAction Action { get; set; }
    public required string Entity { get; set; }
    public required string EntityId { get; set; }
    /// <summary>The code, number or name people know the record by.</summary>
    public required string Label { get; set; }
    /// <summary>JSON list of field, old value and new value.</summary>
    public required string Fields { get; set; }
}

public class SignInEntry
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public required string Email { get; set; }
    /// <summary>signed_in, signed_out or refused.</summary>
    public required string Event { get; set; }
    public string Ip { get; set; } = "";
}

public enum JobStatus { Released, Completed, Cancelled }

public class Job
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public decimal Quantity { get; set; }
    public DateOnly PlannedStart { get; set; }
    public DateOnly PlannedFinish { get; set; }
    /// <summary>Jobs that start on the same day are planned in this order, lowest first. A job somebody moves goes to the front.</summary>
    public int Rank { get; set; }
    public string MadeFor { get; set; } = "";
    /// <summary>The parts list it is made to. Stays the same when a newer version starts. Empty for a product without parts.</summary>
    public int? BomVersionId { get; set; }
    public JobStatus Status { get; set; }
    public decimal CompletedQuantity { get; set; }
    public DateOnly? CompletedOn { get; set; }
    /// <summary>The parts are taken from stock when the first sub-job is finished.</summary>
    public bool PartsTaken { get; set; }
    /// <summary>Cost of the components taken from stock, fixed on that day.</summary>
    public decimal MaterialCostTry { get; set; }
    /// <summary>The day the planned cost was worked out. Empty for older jobs, and when a price was missing.</summary>
    public DateOnly? PlannedCostOn { get; set; }
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    public List<JobPlanLine> Plan { get; set; } = [];
    public List<JobPart> Parts { get; set; } = [];
    public List<TimeEntry> Times { get; set; } = [];
    public List<JobStep> Steps { get; set; } = [];
}

/// <summary>One line of what a job was expected to cost: a part, the hours at a work centre, or the subcontractors. Kept as it was, whatever prices do later.</summary>
public class JobPlanLine
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int? ItemId { get; set; }
    public int? WorkCenterId { get; set; }
    /// <summary>Of the part, or the hours.</summary>
    public decimal Quantity { get; set; }
    public decimal MaterialTry { get; set; }
    public decimal LabourTry { get; set; }
    public decimal MachineTry { get; set; }
    public decimal SubcontractTry { get; set; }
    public decimal OverheadTry { get; set; }
}

/// <summary>Parts a job took from stock. Negative when some were brought back.</summary>
public class JobPart
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public int ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal CostTry { get; set; }
    public DateOnly Date { get; set; }
    public string Note { get; set; } = "";
    public required string CreatedBy { get; set; }
}

/// <summary>A sub-job: one step of a job at one place. When it is finished, its good pieces go on to the next step.</summary>
public class JobStep
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public Job? Job { get; set; }
    public int Sequence { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    /// <summary>Null for work at a subcontractor.</summary>
    public int? WorkCenterId { get; set; }
    public WorkCenterRow? WorkCenter { get; set; }
    public int? LineId { get; set; }
    public ProductionLine? Line { get; set; }
    public decimal SetupHours { get; set; }
    public decimal RunHoursPerUnit { get; set; }
    public decimal SubcontractPriceTry { get; set; }
    public int SubcontractDays { get; set; }
    public int? SupplierId { get; set; }
    public decimal? GoodQuantity { get; set; }
    public DateOnly? DoneOn { get; set; }
    public string DoneBy { get; set; } = "";
}

public class Employee
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public int DepartmentId { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>The day the person was switched off. The pay counts as a cost until then.</summary>
    public DateOnly? LeftOn { get; set; }
}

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
    public int? ShiftId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Hours { get; set; }
    public bool Overtime { get; set; }
    public required string EnteredBy { get; set; }
}

/// <summary>A building or area that holds stock.</summary>
public class Warehouse
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public bool Active { get; set; } = true;
    public List<StockPlace> Places { get; set; } = [];
}

/// <summary>A shelf or bin. Every warehouse also has one place without a code, for goods that lie on no particular shelf.</summary>
public class StockPlace
{
    /// <summary>In the first warehouse. Goods go here when nobody says where.</summary>
    public const int Default = 1;

    public int Id { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public string Code { get; set; } = "";
    public bool Active { get; set; } = true;
}

/// <summary>A count of one warehouse. The differences enter the stock when it is finished.</summary>
public class CountSheet
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public DateOnly StartedOn { get; set; }
    public DateOnly? FinishedOn { get; set; }
    public DateOnly? CancelledOn { get; set; }
    public required string CreatedBy { get; set; }
    public string FinishedBy { get; set; } = "";
    public uint Version { get; set; }
    public List<CountLine> Lines { get; set; } = [];
}

public class CountLine
{
    public int Id { get; set; }
    public int SheetId { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    public int PlaceId { get; set; }
    public StockPlace? Place { get; set; }
    public int? LotId { get; set; }
    public Lot? Lot { get; set; }
    /// <summary>What the records said when the count was entered. Later movements then do not spoil the difference.</summary>
    public decimal Expected { get; set; }
    public decimal? Counted { get; set; }
    public string CountedBy { get; set; } = "";
}

/// <summary>Stock is the sum of these. The database refuses updates and deletes; a mistake is corrected with a new entry.</summary>
public class StockMovement
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>Empty for goods without a number, and for stock from before numbering was switched on.</summary>
    public int? LotId { get; set; }
    public int PlaceId { get; set; } = StockPlace.Default;
    /// <summary>The delivery it left with, so that one delivery of several can be undone.</summary>
    public int? DespatchId { get; set; }
    public required string Reason { get; set; }
    public string Reference { get; set; } = "";
    public required string CreatedBy { get; set; }
    public DateTime At { get; set; }
}

public enum Tracking { None, Lot, Serial }

/// <summary>A batch, or a single piece when the item has serial numbers.</summary>
public class Lot
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public ItemRow? Item { get; set; }
    /// <summary>Our own number, the one on the label.</summary>
    public required string Number { get; set; }
    /// <summary>The number the supplier printed on it.</summary>
    public string SupplierNumber { get; set; } = "";
    /// <summary>The shipment it came with or the job that made it. Tracing follows this.</summary>
    public required string Source { get; set; }
    public DateOnly CreatedOn { get; set; }
}

/// <summary>What the inspector looks at. With limits it is measured, without limits it is a yes or no.</summary>
public class QualityCheck
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public int Sequence { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public string Unit { get; set; } = "";
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
}

public enum InspectionSource { Receipt, Job, Return }
public enum RejectAction { Scrap, ReturnToSupplier }

/// <summary>Goods on hold. They enter the stock only when the check is finished, without the rejected part.</summary>
public class Inspection
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int ItemId { get; set; }
    public InspectionSource Source { get; set; }
    public required string Reference { get; set; }
    /// <summary>Set for received goods, so that pieces sent back are not billed.</summary>
    public int? PurchaseOrderLineId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Rejected { get; set; }
    public RejectAction? Action { get; set; }
    public string Note { get; set; } = "";
    public DateOnly CreatedOn { get; set; }
    public DateOnly? DoneOn { get; set; }
    public string DoneBy { get; set; } = "";
    public uint Version { get; set; }
    public List<InspectionLot> Lots { get; set; } = [];
    public List<InspectionResult> Results { get; set; } = [];
}

public class InspectionLot { public int InspectionId { get; set; } public int LotId { get; set; } public Lot? Lot { get; set; } public decimal Quantity { get; set; } public decimal Rejected { get; set; } }

/// <summary>Keeps the check as it was that day, because the list of checks can change later.</summary>
public class InspectionResult
{
    public int Id { get; set; }
    public int InspectionId { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public string Unit { get; set; } = "";
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
    public decimal? Measured { get; set; }
    public bool Ok { get; set; }
}

/// <summary>Goods a customer sent back. They always go through a quality check.</summary>
public class CustomerReturn
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int OrderId { get; set; }
    public CustomerOrder? Order { get; set; }
    public decimal Quantity { get; set; }
    public required string Reason { get; set; }
    /// <summary>The customer's own despatch note or return invoice.</summary>
    public string CustomerDocument { get; set; } = "";
    public DateOnly Date { get; set; }
    public required string CreatedBy { get; set; }
    /// <summary>The credit given for it.</summary>
    public int? PaymentId { get; set; }
    public uint Version { get; set; }
}

/// <summary>A person at the customer.</summary>
public class Contact
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public required string Name { get; set; }
    public string Title { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Active { get; set; } = true;
}

public enum ActivityKind { Call, Meeting, Email, Note, Task }

/// <summary>Something that was said or done with a customer. A task is something still to do, with a day and a person.</summary>
public class Activity
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    public ActivityKind Kind { get; set; }
    public DateOnly Date { get; set; }
    public required string Text { get; set; }
    public DateOnly? DueOn { get; set; }
    public int? AssigneeId { get; set; }
    public AppUser? Assignee { get; set; }
    public DateOnly? DoneOn { get; set; }
    public string DoneBy { get; set; } = "";
    public required string CreatedBy { get; set; }
}

public enum TicketKind { Complaint, Request, Question }
public enum TicketPriority { Low, Normal, High }
/// <summary>Waiting: the customer has to answer first.</summary>
public enum TicketStatus { Open, Waiting, Closed }

/// <summary>A complaint, request or question from a customer, followed until it is solved.</summary>
public class Ticket
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    public TicketKind Kind { get; set; }
    public TicketPriority Priority { get; set; }
    public TicketStatus Status { get; set; }
    public required string Subject { get; set; }
    public string Description { get; set; } = "";
    public int? AssigneeId { get; set; }
    public AppUser? Assignee { get; set; }
    public DateOnly? DueOn { get; set; }
    public int? OrderId { get; set; }
    public CustomerOrder? Order { get; set; }
    /// <summary>The piece or batch it is about.</summary>
    public int? LotId { get; set; }
    public Lot? Lot { get; set; }
    public int? ReturnId { get; set; }
    public DateOnly CreatedOn { get; set; }
    public required string CreatedBy { get; set; }
    public DateOnly? ClosedOn { get; set; }
    public string Resolution { get; set; } = "";
    public uint Version { get; set; }
    public List<TicketComment> Comments { get; set; } = [];
}

public class TicketComment { public int Id { get; set; } public int TicketId { get; set; } public required string Text { get; set; } public required string CreatedBy { get; set; } public DateTime At { get; set; } }

/// <summary>An account of the uniform chart, or our own sub-account such as 102.01.</summary>
public class LedgerAccount
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public bool Active { get; set; } = true;
}

public enum EntryKind { Opening, Invoice, Bill, Payment, Conversion, Manual, Reversal, Materials, ProductionCost, FinishedGoods, CostOfSales, Expenses, CurrencyDifference, Vat, Advances, AdvancesBack }

/// <summary>An entry in the journal. The database refuses updates and deletes, and an entry that does not balance; a mistake is reversed.</summary>
public class JournalEntry
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Differs from the date when the document belongs to a month that was already closed.</summary>
    public DateOnly DocumentDate { get; set; }
    public EntryKind Kind { get; set; }
    /// <summary>What it was made from, such as Invoice/12. Empty for an entry typed by hand.</summary>
    public string Source { get; set; } = "";
    public string Text { get; set; } = "";
    public int? ReversesId { get; set; }
    public required string CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<JournalLine> Lines { get; set; } = [];
}

public class JournalLine
{
    public int Id { get; set; }
    public int EntryId { get; set; }
    public JournalEntry? Entry { get; set; }
    public int AccountId { get; set; }
    public LedgerAccount? Account { get; set; }
    /// <summary>In TRY. Debit is positive, credit negative.</summary>
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "TRY";
    public decimal CurrencyAmount { get; set; }
    public int? CustomerId { get; set; }
    public int? SupplierId { get; set; }
}

public class Machine
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    /// <summary>The line that stands still while the machine is worked on.</summary>
    public int LineId { get; set; }
    public ProductionLine? Line { get; set; }
    public string Maker { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public bool Active { get; set; } = true;
}

/// <summary>Work that comes back: every so many days, after so many running hours, or whichever comes first.</summary>
public class MaintenancePlan
{
    public int Id { get; set; }
    public int MachineId { get; set; }
    public Machine? Machine { get; set; }
    public required string Name { get; set; }
    public required string NameEn { get; set; }
    public int EveryDays { get; set; }
    public decimal EveryHours { get; set; }
    /// <summary>How long the line stands still.</summary>
    public decimal Hours { get; set; }
    public DateOnly FirstDue { get; set; }
    public DateOnly? LastDone { get; set; }
    public bool Active { get; set; } = true;
}

public enum MaintenanceStatus { Open, Done, Cancelled }

/// <summary>One repair or one planned maintenance.</summary>
public class MaintenanceJob
{
    public int Id { get; set; }
    public required string Number { get; set; }
    public int MachineId { get; set; }
    public Machine? Machine { get; set; }
    public int? PlanId { get; set; }
    public bool Breakdown { get; set; }
    public required string Description { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Expected hours the line stands still.</summary>
    public decimal Hours { get; set; }
    public MaintenanceStatus Status { get; set; }
    public DateOnly? DoneOn { get; set; }
    public string DoneBy { get; set; } = "";
    public decimal ActualHours { get; set; }
    public string Note { get; set; } = "";
    /// <summary>An outside technician, for example.</summary>
    public decimal ServiceCostTry { get; set; }
    /// <summary>Spare parts from our stock, at that day's cost.</summary>
    public decimal PartsCostTry { get; set; }
    public required string CreatedBy { get; set; }
    public uint Version { get; set; }
    public List<MaintenancePart> Parts { get; set; } = [];
}

public class MaintenancePart { public int Id { get; set; } public int MaintenanceJobId { get; set; } public int ItemId { get; set; } public decimal Quantity { get; set; } }

public class Holiday { public DateOnly Date { get; set; } public required string Name { get; set; } }
public class WorkingSaturday { public DateOnly Date { get; set; } }

public class Settings
{
    public int Id { get; set; }
    public required string CompanyName { get; set; }
    public string TaxNumber { get; set; } = "";
    public string TaxOffice { get; set; } = "";
    public string Street { get; set; } = "";
    public string District { get; set; } = "";
    public string City { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Email { get; set; } = "";
    public decimal OverheadPct { get; set; }
    public decimal OvertimePct { get; set; }
    /// <summary>With TICARIFATURA the buyer can refuse an e-Fatura in the system; with TEMELFATURA not.</summary>
    public string InvoiceProfile { get; set; } = "TICARIFATURA";
    /// <summary>First three characters of the official numbers.</summary>
    public string InvoiceSeries { get; set; } = "FTR";
    public string ArchiveSeries { get; set; } = "ARS";
    public string DespatchSeries { get; set; } = "IRS";
    /// <summary>First day of the books, always the first of a month. What happened before is in the opening entry.</summary>
    public DateOnly? BooksStart { get; set; }
    /// <summary>Nothing can be entered up to this day.</summary>
    public DateOnly? BooksClosedUntil { get; set; }
    /// <summary>A purchase above this amount needs somebody with a high enough limit. Empty means nothing has to be approved.</summary>
    public decimal? ApprovalFromTry { get; set; }
    /// <summary>Parts with at least this many days until they are usable are bought for the sales forecast.</summary>
    public int ForecastLeadDays { get; set; } = 30;

    public string Address => string.Join(", ", new[] { Street, $"{PostalCode} {District}".Trim(), City, "Türkiye" }.Where(x => x != ""));
}
