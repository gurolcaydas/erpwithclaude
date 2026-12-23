using System.Globalization;
using System.Xml.Linq;

namespace Erp.Core;

/// <param name="TaxNumber">VKN or TCKN. For a buyer abroad, their own tax number or empty.</param>
public sealed record UblParty(
    string Name, string TaxNumber, string TaxOffice, string Street, string District, string City, string PostalCode, string CountryCode, string Country, string Email);

public sealed record UblLine(string Code, string Name, decimal Quantity, string Unit, decimal UnitPrice, decimal VatPct, string CustomsCode)
{
    public decimal Net => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
    public decimal Vat => Math.Round(Net * VatPct / 100, 2, MidpointRounding.AwayFromZero);
}

public enum InvoiceKind { EInvoice, EArchive, Export }

/// <param name="Profile">TEMELFATURA or TICARIFATURA. Only used for <see cref="InvoiceKind.EInvoice"/>.</param>
public sealed record UblInvoice(
    string Number, Guid Uuid, DateTime IssuedAt, InvoiceKind Kind, string Profile, string Currency, decimal ExchangeRate,
    UblParty Seller, UblParty Buyer, IReadOnlyList<UblLine> Lines, string OrderNumber, DateOnly OrderDate,
    string? DespatchNumber, DateOnly? DespatchDate, Incoterm Terms, TransportMode Mode, DateOnly? DueDate, string Note)
{
    public decimal Net => Lines.Sum(l => l.Net);
    public decimal Vat => Kind == InvoiceKind.Export ? 0 : Lines.Sum(l => l.Vat);
    public decimal Total => Net + Vat;
}

/// <param name="CarrierTaxNumber">Empty when we deliver with our own vehicle.</param>
/// <param name="DriverId">The driver's TCKN or passport number.</param>
public sealed record UblDespatch(
    string Number, Guid Uuid, DateTime IssuedAt, DateTime LeavesAt, UblParty Seller, UblParty Buyer, UblParty DeliverTo,
    IReadOnlyList<UblLine> Lines, string OrderNumber, DateOnly OrderDate,
    string CarrierName, string CarrierTaxNumber, string DriverFirstName, string DriverLastName, string DriverId, string Plate);

/// <summary>
/// Writes e-Fatura, e-Arşiv and e-İrsaliye documents in the UBL-TR 1.2.1 format of Gelir İdaresi Başkanlığı.
/// They are not signed: the company's financial seal (mali mühür) is added by the integrator that sends them.
/// </summary>
public static class Ubl
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";

    /// <summary>An export invoice is addressed to the customs administration; the real buyer is named separately.</summary>
    private static readonly UblParty Customs = new("Gümrük ve Ticaret Bakanlığı Gümrükler Genel Müdürlüğü - Bilgi İşlem Dairesi Başkanlığı", "1460415308", "Ulus",
        "Üniversiteler Mahallesi Dumlupınar Bulvarı No:151", "Çankaya", "Ankara", "06800", "TR", "Türkiye", "");

    /// <summary>Official codes for the units we use on stock cards.</summary>
    public static readonly IReadOnlyDictionary<string, string> Units = new Dictionary<string, string>
    {
        ["adet"] = "C62", ["set"] = "SET", ["çift"] = "PR", ["m"] = "MTR", ["m²"] = "MTK", ["m³"] = "MTQ", ["kg"] = "KGM", ["g"] = "GRM", ["l"] = "LTR",
    };

    public static XDocument Invoice(UblInvoice d)
    {
        XNamespace ns = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        var export = d.Kind == InvoiceKind.Export;
        var profile = d.Kind switch { InvoiceKind.Export => "IHRACAT", InvoiceKind.EArchive => "EARSIVFATURA", _ => d.Profile };
        XElement Money(string name, decimal amount) => new(Cbc + name, new XAttribute("currencyID", d.Currency), Amount(amount));
        XElement Tax(decimal net, decimal vat, decimal pct) => new(Cac + "TaxSubtotal", Money("TaxableAmount", net), Money("TaxAmount", vat), B("Percent", Number(pct)),
            new XElement(Cac + "TaxCategory",
                export ? B("TaxExemptionReasonCode", "301") : null, export ? B("TaxExemptionReason", "11/1-a Mal İhracatı") : null,
                new XElement(Cac + "TaxScheme", B("Name", "KDV"), B("TaxTypeCode", "0015"))));
        decimal Vat(UblLine l) => export ? 0 : l.Vat;
        decimal Pct(UblLine l) => export ? 0 : l.VatPct;

        return new XDocument(new XElement(ns + "Invoice", Namespaces(),
            Unsigned(), B("UBLVersionID", "2.1"), B("CustomizationID", "TR1.2.1"), B("ProfileID", profile), B("ID", d.Number), B("CopyIndicator", "false"), B("UUID", d.Uuid.ToString()),
            B("IssueDate", Date(d.IssuedAt)), B("IssueTime", Time(d.IssuedAt)), B("InvoiceTypeCode", export ? "ISTISNA" : "SATIS"),
            d.Note == "" ? null : B("Note", d.Note), B("DocumentCurrencyCode", d.Currency), B("LineCountNumeric", d.Lines.Count.ToString()),
            new XElement(Cac + "OrderReference", B("ID", d.OrderNumber), B("IssueDate", Date(d.OrderDate))),
            d.DespatchNumber is null ? null : new XElement(Cac + "DespatchDocumentReference", B("ID", d.DespatchNumber), B("IssueDate", Date(d.DespatchDate!.Value))),
            // Without this the sending channel has to be guessed for an e-Arşiv invoice.
            d.Kind == InvoiceKind.EArchive ? new XElement(Cac + "AdditionalDocumentReference", B("ID", "ELEKTRONIK"), B("IssueDate", Date(d.IssuedAt)), B("DocumentTypeCode", "SEND_TYPE")) : null,
            Signature(d.Seller),
            new XElement(Cac + "AccountingSupplierParty", Party("Party", d.Seller)),
            new XElement(Cac + "AccountingCustomerParty", Party("Party", export ? Customs : d.Buyer)),
            export ? new XElement(Cac + "BuyerCustomerParty", ForeignParty(d.Buyer)) : null,
            d.DueDate is { } due ? new XElement(Cac + "PaymentTerms", B("Note", "Vade: " + due.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)), B("PaymentDueDate", Date(due))) : null,
            d.Currency == "TRY" ? null : new XElement(Cac + "PricingExchangeRate", B("SourceCurrencyCode", d.Currency), B("TargetCurrencyCode", "TRY"),
                B("CalculationRate", Number(Math.Round(d.ExchangeRate, 6))), B("Date", Date(d.IssuedAt))),
            new XElement(Cac + "TaxTotal", Money("TaxAmount", d.Vat), d.Lines.GroupBy(Pct).OrderBy(g => g.Key).Select(g => Tax(g.Sum(l => l.Net), g.Sum(Vat), g.Key))),
            new XElement(Cac + "LegalMonetaryTotal", Money("LineExtensionAmount", d.Net), Money("TaxExclusiveAmount", d.Net), Money("TaxInclusiveAmount", d.Total), Money("PayableAmount", d.Total)),
            d.Lines.Select((l, i) => new XElement(Cac + "InvoiceLine", B("ID", (i + 1).ToString()), Quantity("InvoicedQuantity", l), Money("LineExtensionAmount", l.Net),
                export ? new XElement(Cac + "Delivery", Address("DeliveryAddress", d.Buyer),
                    new XElement(Cac + "DeliveryTerms", new XElement(Cbc + "ID", new XAttribute("schemeID", "INCOTERMS"), d.Terms.ToString())),
                    new XElement(Cac + "Shipment", B("ID", (i + 1).ToString()), new XElement(Cac + "GoodsItem", B("RequiredCustomsID", l.CustomsCode)),
                        new XElement(Cac + "ShipmentStage", B("TransportModeCode", d.Mode switch { TransportMode.Sea => "1", TransportMode.Air => "4", _ => "3" })))) : null,
                new XElement(Cac + "TaxTotal", Money("TaxAmount", Vat(l)), Tax(l.Net, Vat(l), Pct(l))),
                Item(l), new XElement(Cac + "Price", new XElement(Cbc + "PriceAmount", new XAttribute("currencyID", d.Currency), Number(l.UnitPrice)))))));
    }

    public static XDocument Despatch(UblDespatch d)
    {
        XNamespace ns = "urn:oasis:names:specification:ubl:schema:xsd:DespatchAdvice-2";
        return new XDocument(new XElement(ns + "DespatchAdvice", Namespaces(),
            Unsigned(), B("UBLVersionID", "2.1"), B("CustomizationID", "TR1.2.1"), B("ProfileID", "TEMELIRSALIYE"), B("ID", d.Number), B("CopyIndicator", "false"), B("UUID", d.Uuid.ToString()),
            B("IssueDate", Date(d.IssuedAt)), B("IssueTime", Time(d.IssuedAt)), B("DespatchAdviceTypeCode", "SEVK"), B("LineCountNumeric", d.Lines.Count.ToString()),
            new XElement(Cac + "OrderReference", B("ID", d.OrderNumber), B("IssueDate", Date(d.OrderDate))),
            Signature(d.Seller),
            new XElement(Cac + "DespatchSupplierParty", Party("Party", d.Seller)), new XElement(Cac + "DeliveryCustomerParty", Party("Party", d.Buyer)),
            new XElement(Cac + "Shipment", B("ID", "1"),
                d.DriverLastName == "" ? null : new XElement(Cac + "ShipmentStage",
                    new XElement(Cac + "TransportMeans", new XElement(Cac + "RoadTransport", new XElement(Cbc + "LicensePlateID", new XAttribute("schemeID", IsTurkishPlate(d.Plate) ? "PLAKA" : "YABANCIPLAKA"), d.Plate))),
                    new XElement(Cac + "DriverPerson", B("FirstName", d.DriverFirstName), B("FamilyName", d.DriverLastName), B("Title", "Şoför"), B("NationalityID", d.DriverId))),
                new XElement(Cac + "Delivery", Address("DeliveryAddress", d.DeliverTo),
                    d.CarrierTaxNumber == "" ? null : Party("CarrierParty", d.DeliverTo with { Name = d.CarrierName, TaxNumber = d.CarrierTaxNumber, TaxOffice = "", Street = "", Email = "" }),
                    new XElement(Cac + "Despatch", B("ActualDespatchDate", Date(d.LeavesAt)), B("ActualDespatchTime", Time(d.LeavesAt))))),
            d.Lines.Select((l, i) => new XElement(Cac + "DespatchLine", B("ID", (i + 1).ToString()), Quantity("DeliveredQuantity", l),
                new XElement(Cac + "OrderLineReference", B("LineID", (i + 1).ToString())), Item(l)))));
    }

    public static bool IsTurkishPlate(string plate) => System.Text.RegularExpressions.Regex.IsMatch(plate, "^(0[1-9]|[1-7][0-9]|8[01])[A-Z]+[0-9]+$");

    private static XAttribute[] Namespaces() => [new(XNamespace.Xmlns + "cac", Cac), new(XNamespace.Xmlns + "cbc", Cbc), new(XNamespace.Xmlns + "ext", Ext)];

    /// <summary>The place where the integrator puts the electronic seal.</summary>
    private static XElement Unsigned() => new(Ext + "UBLExtensions", new XElement(Ext + "UBLExtension", new XElement(Ext + "ExtensionContent", new XElement(XName.Get("Unsigned", "urn:erp:unsigned")))));

    private static XElement Signature(UblParty seller) => new(Cac + "Signature", new XElement(Cbc + "ID", new XAttribute("schemeID", "VKN_TCKN"), seller.TaxNumber), Party("SignatoryParty", seller),
        new XElement(Cac + "DigitalSignatureAttachment", new XElement(Cac + "ExternalReference", B("URI", "#Signature"))));

    private static XElement Party(string element, UblParty p)
    {
        var person = p.TaxNumber.Length == 11;
        var split = p.Name.LastIndexOf(' ');
        return new XElement(Cac + element,
            new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", person ? "TCKN" : "VKN"), p.TaxNumber)),
            new XElement(Cac + "PartyName", B("Name", p.Name)), Address("PostalAddress", p),
            p.TaxOffice == "" ? null : new XElement(Cac + "PartyTaxScheme", new XElement(Cac + "TaxScheme", B("Name", p.TaxOffice))),
            p.Email == "" ? null : new XElement(Cac + "Contact", B("ElectronicMail", p.Email)),
            person ? new XElement(Cac + "Person", B("FirstName", split < 0 ? p.Name : p.Name[..split]), B("FamilyName", split < 0 ? p.Name : p.Name[(split + 1)..])) : null);
    }

    private static XElement ForeignParty(UblParty p) => new(Cac + "Party",
        new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "PARTYTYPE"), "EXPORT")),
        new XElement(Cac + "PartyName", B("Name", p.Name)), Address("PostalAddress", p),
        new XElement(Cac + "PartyLegalEntity", B("RegistrationName", p.Name), p.TaxNumber == "" ? null : B("CompanyID", p.TaxNumber)),
        p.Email == "" ? null : new XElement(Cac + "Contact", B("ElectronicMail", p.Email)));

    private static XElement Address(string element, UblParty p) => new(Cac + element,
        p.Street == "" ? null : B("StreetName", p.Street), B("CitySubdivisionName", p.District), B("CityName", p.City), p.PostalCode == "" ? null : B("PostalZone", p.PostalCode),
        new XElement(Cac + "Country", B("IdentificationCode", p.CountryCode), B("Name", p.Country)));

    private static XElement Item(UblLine l) => new(Cac + "Item", B("Name", l.Name), new XElement(Cac + "SellersItemIdentification", B("ID", l.Code)));
    private static XElement Quantity(string element, UblLine l) => new(Cbc + element, new XAttribute("unitCode", Units[l.Unit]), Number(l.Quantity));
    private static XElement B(string name, string value) => new(Cbc + name, value);
    private static string Date(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Time(DateTime d) => d.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    private static string Amount(decimal n) => n.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Number(decimal n) => n.ToString("0.######", CultureInfo.InvariantCulture);
}
