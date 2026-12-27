using System.Xml.Linq;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

public record DeliveryAddress(string Street, string District, string City, string PostalCode);

/// <param name="LeavesAt">Local time in Türkiye.</param>
/// <param name="Quantity">Null ships everything that is still open.</param>
/// <param name="WarehouseId">Null takes the goods from any warehouse.</param>
/// <param name="DeliverTo">Null means the customer's address. For an export: the port or customs office in Türkiye.</param>
public record DespatchInput(DateTime LeavesAt, string CarrierName, string CarrierTaxNumber, string DriverFirstName, string DriverLastName, string DriverId, string Plate, DeliveryAddress? DeliverTo, List<int>? Lots = null, decimal? Quantity = null, int? WarehouseId = null);
public record InvoiceInput(decimal ExchangeRate, DateOnly? DueDate, TransportMode Mode, string Note);

/// <summary>Writes the official documents and hands them to the integrator. Callers run it inside a transaction.</summary>
public class EDocumentService(ErpDb db, PlanningService planning, IEDocumentGateway gateway)
{
    /// <summary>The tax number the tax office asks for when the buyer has none in Türkiye.</summary>
    private const string ForeignBuyer = "2222222222";

    public async Task<Despatch> WriteDespatch(CustomerOrder order, decimal quantity, DespatchInput r, string by)
    {
        var company = await db.Settings.SingleAsync();
        CheckCompany(company);
        var customer = order.Customer!;
        var abroad = customer.CountryCode != "TR";
        if (!abroad) CheckTurkishCustomer(customer);
        var to = r.DeliverTo ?? new DeliveryAddress(customer.Street, customer.District, customer.City, customer.PostalCode);
        if (to.District.Trim() == "" || to.City.Trim() == "" || !IsPostalCode(to.PostalCode)) throw new RuleException("despatch_address");
        var carrier = r.CarrierTaxNumber.Trim();
        var plate = r.Plate.Replace(" ", "").ToUpperInvariant();
        if (carrier != "" && (!TaxNumbers.IsValid(carrier) || r.CarrierName.Trim() == "")) throw new RuleException("despatch_carrier");
        var driver = r.DriverLastName.Trim() != "";
        if (driver && (r.DriverFirstName.Trim() == "" || r.DriverId.Trim() == "" || plate == "") || !driver && carrier == "") throw new RuleException("despatch_driver");
        var now = planning.LocalNow;
        if (r.LeavesAt < now.AddDays(-7) || r.LeavesAt > now.AddDays(30)) throw new RuleException("despatch_time");
        var line = Line(order.Item!, quantity, 0);
        var buyer = Party(customer);
        var doc = new UblDespatch(await db.NextOfficialNumber(company.DespatchSeries, now.Year), Guid.NewGuid(), now, r.LeavesAt, Party(company), buyer with { TaxNumber = abroad ? ForeignBuyer : buyer.TaxNumber },
            buyer with { Street = to.Street.Trim(), District = to.District.Trim(), City = to.City.Trim(), PostalCode = to.PostalCode, CountryCode = "TR", Country = "Türkiye" },
            [line], order.Number, order.OrderDate, r.CarrierName.Trim(), carrier, r.DriverFirstName.Trim(), r.DriverLastName.Trim(), r.DriverId.Trim(), plate);
        var row = new Despatch
        {
            Number = doc.Number, Uuid = doc.Uuid, OrderId = order.Id, Quantity = quantity, IssuedAt = planning.Now, Xml = Text(Ubl.Despatch(doc)), CreatedBy = by, LeavesAt = DateTime.SpecifyKind(r.LeavesAt, DateTimeKind.Unspecified),
            CarrierName = doc.CarrierName, CarrierTaxNumber = carrier, DriverFirstName = doc.DriverFirstName, DriverLastName = doc.DriverLastName, DriverId = doc.DriverId, Plate = plate,
        };
        db.Add(row);
        return row;
    }

    /// <param name="despatch">The delivery to invoice. Null invoices the whole order.</param>
    /// <param name="cancellation">Set to invoice the parts of a cancelled order instead of the delivery.</param>
    public async Task<Invoice> WriteInvoice(CustomerOrder order, Despatch? despatch, OrderCancellation? cancellation, InvoiceInput r, string by)
    {
        var company = await db.Settings.SingleAsync();
        CheckCompany(company);
        var customer = order.Customer!;
        var abroad = customer.CountryCode != "TR";
        // Nothing crosses the border when a cancelled order is charged, so that is not an export invoice.
        var kind = abroad ? cancellation is null ? InvoiceKind.Export : InvoiceKind.EArchive : customer.EInvoiceUser ? InvoiceKind.EInvoice : InvoiceKind.EArchive;
        if (!abroad) CheckTurkishCustomer(customer);
        else if (customer.District == "" || customer.City == "" || customer.CountryCode.Length != 2) throw new RuleException("customer_incomplete", customer.Name);
        if (kind == InvoiceKind.Export && !(order.Item!.CustomsCode.Length == 12 && order.Item.CustomsCode.All(char.IsAsciiDigit))) throw new RuleException("customs_code", order.Item.Code);
        if (order.Currency != "TRY" && r.ExchangeRate is <= 0 or > 1_000_000) throw new RuleException("exchange_rate_invalid");
        var now = planning.LocalNow;
        if (r.DueDate < DateOnly.FromDateTime(now)) throw new RuleException("due_date");
        var lines = cancellation is null ? [Line(order.Item!, despatch?.Quantity ?? order.Quantity, order.UnitPrice)]
            : cancellation.Charges.OrderBy(c => c.Id).Select(c => new UblLine(c.Code == "" ? "-" : c.Code, c.Name, c.Quantity, c.Unit, c.UnitPrice, c.VatPct, "")).ToList();
        if (lines.Count == 0) throw new RuleException("nothing_to_invoice");
        var series = kind == InvoiceKind.EArchive ? company.ArchiveSeries : company.InvoiceSeries;
        var buyer = Party(customer);
        var doc = new UblInvoice(await db.NextOfficialNumber(series, now.Year), Guid.NewGuid(), now, kind, company.InvoiceProfile, order.Currency, order.Currency == "TRY" ? 1 : r.ExchangeRate,
            Party(company), abroad && kind == InvoiceKind.EArchive ? buyer with { TaxNumber = ForeignBuyer } : buyer, lines, order.Number, order.OrderDate,
            despatch?.Number, despatch is null ? null : DateOnly.FromDateTime(planning.Local(despatch.IssuedAt)), order.Terms, r.Mode, r.DueDate, r.Note.Trim());
        var row = new Invoice
        {
            Number = doc.Number, Uuid = doc.Uuid, OrderId = order.Id, CancellationId = cancellation?.Id, DespatchId = despatch?.Id, IssuedAt = planning.Now, Xml = Text(Ubl.Invoice(doc)), CreatedBy = by,
            Kind = kind, Currency = doc.Currency, ExchangeRate = doc.ExchangeRate, Net = doc.Net, Vat = doc.Vat, Total = doc.Total, DueDate = r.DueDate,
        };
        db.Add(row);
        return row;
    }

    public async Task Send(EDocument doc, CancellationToken cancel)
    {
        if (!gateway.Connected) throw new RuleException("edoc_not_connected");
        if (doc.Status is not (EDocumentStatus.Ready or EDocumentStatus.Sending or EDocumentStatus.Failed)) throw new RuleException("edoc_status");
        // Saved first: if the answer is lost, the document is known to be perhaps sent and can no longer be cancelled here.
        doc.Status = EDocumentStatus.Sending;
        await db.SaveChangesAsync(cancel);
        var customer = doc.Order!.Customer!;
        await Record(doc, await gateway.Send(doc, doc is Despatch ? customer.EDespatchAlias : customer.EInvoiceAlias, cancel), cancel);
    }

    public async Task Refresh(EDocument doc, CancellationToken cancel)
    {
        if (doc.Status is not (EDocumentStatus.Sending or EDocumentStatus.Sent)) throw new RuleException("edoc_status");
        await Record(doc, await gateway.Status(doc, cancel), cancel);
    }

    private async Task Record(EDocument doc, GatewayAnswer answer, CancellationToken cancel)
    {
        (doc.Status, doc.StatusNote) = (answer.Status, answer.Note);
        await db.SaveChangesAsync(cancel);
    }

    private static UblLine Line(ItemRow item, decimal quantity, decimal price) =>
        Ubl.Units.ContainsKey(item.StockUnit) ? new(item.Code, item.Name, quantity, item.StockUnit, price, item.VatPct, item.CustomsCode) : throw new RuleException("unit_unknown", item.StockUnit);

    private static UblParty Party(Settings s) => new(s.CompanyName, s.TaxNumber, s.TaxOffice, s.Street, s.District, s.City, s.PostalCode, "TR", "Türkiye", s.Email);
    private static UblParty Party(Customer c) => new(c.Name, c.TaxNumber, c.TaxOffice, c.Street, c.District, c.City, c.PostalCode, c.CountryCode, c.Country, c.Email);

    private static void CheckCompany(Settings s)
    {
        if (!TaxNumbers.IsValid(s.TaxNumber) || s.TaxOffice == "" || s.District == "" || s.City == "" || !IsPostalCode(s.PostalCode)) throw new RuleException("company_incomplete");
    }

    private static void CheckTurkishCustomer(Customer c)
    {
        if (!TaxNumbers.IsValid(c.TaxNumber) || c.District == "" || c.City == "") throw new RuleException("customer_incomplete", c.Name);
    }

    public static bool IsPostalCode(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, "^(0[1-9]|[1-7][0-9]|8[01])[0-9]{3}$");

    private static string Text(XDocument x) => new XDeclaration("1.0", "UTF-8", null) + "\n" + x.ToString(SaveOptions.DisableFormatting);
}
