using System.Globalization;
using System.Text;

namespace Erp.Api;

public enum ExcelKind { Text, Number, Date, YesNo, Type, Department, Unit, Mode, Terms, Tracking }

/// <param name="Required">Needed for a new record. In a row for an existing record, only the key columns are.</param>
public record ExcelColumn(string Key, string Tr, string En, ExcelKind Kind = ExcelKind.Text, bool Required = false, bool IsKey = false, string HintTr = "", string HintEn = "")
{
    public string Title(bool english) => english ? En : Tr;
}

public record ExcelSheet(string Key, string Tr, string En, ExcelColumn[] Columns, string HintTr = "", string HintEn = "")
{
    public string Title(bool english) => english ? En : Tr;
}

/// <summary>The sheets and columns of the import file, in the order they are loaded. Files in both languages are understood.</summary>
public static class ExcelSheets
{
    private static ExcelColumn Key(string key, string tr, string en, string hintTr = "", string hintEn = "") => new(key, tr, en, ExcelKind.Text, true, true, hintTr, hintEn);

    public static readonly ExcelSheet[] All =
    [
        new("departments", "Bölümler", "Departments",
        [
            Key("code", "Bölüm kodu", "Department code"),
            new("name", "Bölüm adı", "Department name", Required: true),
            new("nameEn", "İngilizce adı", "English name"),
            new("type", "Bölüm türü", "Department type", ExcelKind.Department, HintTr: "Üretim, Destek veya Yönetim. Boşsa Üretim.", HintEn: "Production, Support or Management. Production if empty."),
        ], "Ürünlerin yapıldığı yerler ile destek ve yönetim bölümleri.", "The places where you make your products, and the support and management departments."),
        new("suppliers", "Tedarikçiler", "Suppliers",
        [
            Key("code", "Tedarikçi kodu", "Supplier code"),
            new("name", "Tedarikçi adı", "Supplier name", Required: true),
            new("city", "Şehir", "City", Required: true),
            new("country", "Ülke", "Country", Required: true),
            new("email", "E-posta", "Email"),
            new("paymentDays", "Ödeme vadesi (gün)", "Payment days", ExcelKind.Number, HintTr: "Boşsa 30.", HintEn: "30 if empty."),
            new("mode", "Taşıma", "Transport", ExcelKind.Mode, true),
            new("terms", "Teslim şekli", "Delivery terms", ExcelKind.Terms, HintTr: "EXW, FOB, DAP gibi. Türkiye'deki tedarikçide boşsa DAP.", HintEn: "Such as EXW, FOB or DAP. DAP if empty for a supplier in Türkiye."),
            new("transitDays", "Yol süresi (gün)", "Transit days", ExcelKind.Number, true),
            new("customsDays", "Gümrük süresi (gün)", "Customs days", ExcelKind.Number),
            new("currency", "Taşıma para birimi", "Freight currency", HintTr: "Boşsa TRY.", HintEn: "TRY if empty."),
            new("originCharges", "Çıkış masrafı", "Origin charges", ExcelKind.Number, HintTr: "Sevkiyat başına.", HintEn: "For one shipment."),
            new("freightPerKg", "Navlun (kg başına)", "Freight per kg", ExcelKind.Number),
            new("forwardingFee", "Nakliyeci ücreti", "Forwarding fee", ExcelKind.Number, HintTr: "Sevkiyat başına.", HintEn: "For one shipment."),
            new("insurancePct", "Sigorta %", "Insurance %", ExcelKind.Number),
            new("customsFeeTry", "Gümrük müşaviri (TRY)", "Customs broker (TRY)", ExcelKind.Number, HintTr: "Sevkiyat başına.", HintEn: "For one shipment."),
        ], "Deniz ve hava gibi iki taşıma yolu için tedarikçiyi iki satır yazın.", "For two ways of transport, such as sea and air, write the supplier in two rows."),
        new("items", "Parçalar", "Parts",
        [
            Key("code", "Parça kodu", "Part code"),
            new("name", "Parça adı", "Part name", Required: true),
            new("nameEn", "İngilizce adı", "English name"),
            new("type", "Tür", "Type", ExcelKind.Type, true),
            new("department", "Bölüm kodu", "Department code", HintTr: "Üretilen parçalarda zorunlu.", HintEn: "Needed for parts made here."),
            new("unit", "Stok birimi", "Stock unit", ExcelKind.Unit, HintTr: "Boşsa adet.", HintEn: "Pieces (adet) if empty."),
            new("whole", "Yalnızca tam sayı", "Whole numbers only", ExcelKind.YesNo, HintTr: "Boşsa adet, set ve çift için Evet, diğerleri için Hayır.", HintEn: "If empty: Yes for adet, set and çift, No for the others."),
            new("purchaseUnit", "Alış birimi", "Purchase unit", ExcelKind.Unit, HintTr: "Stok biriminden farklıysa.", HintEn: "If it differs from the stock unit."),
            new("purchaseToStock", "Bir alış birimindeki stok miktarı", "Stock units in one purchase unit", ExcelKind.Number, HintTr: "Örneğin 1 kg boru 1,25 m ise 1,25.", HintEn: "For example 1.25 if 1 kg of tube is 1.25 m."),
            new("weight", "Ağırlık (kg)", "Weight (kg)", ExcelKind.Number, HintTr: "Bir stok birimi için. Navlun hesabında kullanılır.", HintEn: "Of one stock unit. Used for freight."),
            new("safety", "Emniyet stoğu", "Safety stock", ExcelKind.Number),
            new("inboundDays", "Mal kabul süresi (gün)", "Goods-in days", ExcelKind.Number),
            new("jobLot", "İş emri katı", "Job lot size", ExcelKind.Number, HintTr: "Üretim miktarı bunun katına yuvarlanır.", HintEn: "Job quantities are rounded up to a multiple of this."),
            new("vat", "KDV %", "VAT %", ExcelKind.Number, HintTr: "Satışta. Boşsa 20.", HintEn: "When sold. 20 if empty."),
            new("customsCode", "GTİP", "Customs code", HintTr: "12 hane.", HintEn: "12 digits."),
            new("barcode", "Barkod", "Barcode"),
            new("tracking", "Numara takibi", "Number tracking", ExcelKind.Tracking, HintTr: "Boşsa Yok.", HintEn: "None if empty."),
            new("inspect", "Kalite kontrolü gerekir", "Needs a quality check", ExcelKind.YesNo),
        ], "Ham madde, satın alınan parça, yarı mamul ve mamullerin hepsi.", "All materials, bought parts, sub-assemblies and products."),
        new("bom", "Ürün ağacı", "Bill of materials",
        [
            Key("parent", "Ürün kodu", "Product code"),
            Key("component", "Parça kodu", "Part code"),
            new("quantity", "Miktar", "Quantity", ExcelKind.Number, true, HintTr: "Bir ürün için, parçanın stok biriminde.", HintEn: "For one product, in the stock unit of the part."),
            new("scrap", "Fire %", "Scrap %", ExcelKind.Number),
        ], "Her satır bir ürünün bir parçasıdır. Alt parçaların kendi satırları olur. Listede olmayan parçalar silinmez.", "Each row is one part of one product. Sub-assemblies have their own rows. Parts that are not listed are not removed."),
        new("purchasePrices", "Alış fiyatları", "Purchase prices",
        [
            Key("item", "Parça kodu", "Part code"),
            Key("supplier", "Tedarikçi kodu", "Supplier code"),
            new("supplierItemCode", "Tedarikçinin parça kodu", "Supplier's part code", HintTr: "Boşsa sizin kodunuz.", HintEn: "Your own code if empty."),
            new("leadDays", "Tedarik süresi (gün)", "Lead time (days)", ExcelKind.Number, true, HintTr: "Tedarikçiden çıkana kadar. Yol süresi hariç.", HintEn: "Until it leaves the supplier, without the transit days."),
            new("minOrder", "En az sipariş", "Minimum order", ExcelKind.Number, HintTr: "Stok biriminde.", HintEn: "In stock units."),
            new("lot", "Sipariş katı", "Order multiple", ExcelKind.Number, HintTr: "Stok biriminde.", HintEn: "In stock units."),
            new("duty", "Gümrük vergisi %", "Customs duty %", ExcelKind.Number),
            new("from", "Bu miktardan itibaren", "From quantity", ExcelKind.Number, HintTr: "Miktara göre fiyat için ek satır yazın. Alış biriminde.", HintEn: "Add a row for each quantity price. In purchase units."),
            new("price", "Alış fiyatı", "Purchase price", ExcelKind.Number, true, HintTr: "Bir alış birimi için, KDV hariç.", HintEn: "For one purchase unit, without VAT."),
            new("currency", "Para birimi", "Currency", HintTr: "Boşsa TRY.", HintEn: "TRY if empty."),
            new("validFrom", "Başlangıç", "Valid from", ExcelKind.Date, HintTr: "Boşsa bugün.", HintEn: "Today if empty."),
            new("lastDay", "Son gün", "Last day", ExcelKind.Date),
            new("mode", "Taşıma", "Transport", ExcelKind.Mode, HintTr: "Tedarikçinin birden fazla taşıma yolu varsa.", HintEn: "If the supplier has more than one."),
            new("inPlan", "Planda kullan", "Use in the plan", ExcelKind.YesNo, HintTr: "Parça başına bir tedarikçi. Boşsa ilk yazılan.", HintEn: "One supplier for each part. The first one if empty."),
        ]),
        new("salesPrices", "Satış fiyatları", "Sales prices",
        [
            Key("item", "Parça kodu", "Part code"),
            new("from", "Bu miktardan itibaren", "From quantity", ExcelKind.Number),
            new("price", "Satış fiyatı", "Sales price", ExcelKind.Number, true, HintTr: "Bir stok birimi için, KDV hariç.", HintEn: "For one stock unit, without VAT."),
            new("currency", "Para birimi", "Currency", HintTr: "Boşsa TRY.", HintEn: "TRY if empty."),
            new("validFrom", "Başlangıç", "Valid from", ExcelKind.Date, HintTr: "Boşsa bugün.", HintEn: "Today if empty."),
            new("lastDay", "Son gün", "Last day", ExcelKind.Date),
        ], "Herkes için geçerli liste. Müşteriye özel fiyatlar ekrandan girilir.", "The general list. Prices for one customer are entered on the screen."),
        new("stock", "Stok", "Stock",
        [
            Key("item", "Parça kodu", "Part code"),
            new("counted", "Eldeki miktar", "Quantity in stock", ExcelKind.Number, true, HintTr: "Stok biriminde toplam. Farkı ERP kaydeder.", HintEn: "The total, in stock units. The ERP records the difference."),
        ], "Parçayı bir kez yazın. Listede olmayan parçaların stoğu değişmez.", "Write each part once. Parts that are not listed keep their stock."),
    ];

    /// <summary>What a cell with choices may contain: the value, how we write it, and other words people use for it.</summary>
    public static readonly (ExcelKind Kind, string Value, string Tr, string En, string[] Also)[] Words =
    [
        (ExcelKind.YesNo, "yes", "Evet", "Yes", ["e", "y", "x", "1", "true", "var"]),
        (ExcelKind.YesNo, "no", "Hayır", "No", ["h", "n", "0", "false", "yok"]),
        (ExcelKind.Type, "Make", "Üretilen", "Made here", ["make", "made", "üretim", "mamul", "yarı mamul"]),
        (ExcelKind.Type, "Buy", "Satın alınan", "Bought", ["buy", "satın alma", "satınalma", "ham madde", "hammadde"]),
        (ExcelKind.Department, "Production", "Üretim", "Production", []),
        (ExcelKind.Department, "Support", "Destek", "Support", []),
        (ExcelKind.Department, "Management", "Yönetim", "Management", ["idare", "idari"]),
        (ExcelKind.Mode, "Road", "Kara", "Road", ["karayolu", "truck"]),
        (ExcelKind.Mode, "Sea", "Deniz", "Sea", ["denizyolu"]),
        (ExcelKind.Mode, "Air", "Hava", "Air", ["havayolu", "uçak"]),
        (ExcelKind.Tracking, "None", "Yok", "None", ["hayır", "no"]),
        (ExcelKind.Tracking, "Lot", "Parti", "Batch", ["lot"]),
        (ExcelKind.Tracking, "Serial", "Seri", "Serial", ["seri no", "serial number"]),
        (ExcelKind.Unit, "adet", "adet", "adet", ["ad", "pcs", "pc", "piece", "pieces", "ea"]),
        (ExcelKind.Unit, "set", "set", "set", ["takım", "tk"]),
        (ExcelKind.Unit, "çift", "çift", "çift", ["pair"]),
        (ExcelKind.Unit, "m", "m", "m", ["mt", "mtr", "metre", "meter"]),
        (ExcelKind.Unit, "m²", "m²", "m²", ["m2", "metrekare"]),
        (ExcelKind.Unit, "m³", "m³", "m³", ["m3", "metreküp"]),
        (ExcelKind.Unit, "kg", "kg", "kg", ["kilo", "kilogram"]),
        (ExcelKind.Unit, "g", "g", "g", ["gr", "gram"]),
        (ExcelKind.Unit, "l", "l", "l", ["lt", "litre", "liter"]),
        .. Enum.GetNames<Core.Incoterm>().Select(t => (ExcelKind.Terms, t, t, t, Array.Empty<string>())),
    ];

    /// <summary>Compares names without case, accents, spaces and signs, so that "PARÇA KODU *" is still "Parça kodu".</summary>
    public static string Plain(string s) => string.Concat(s.Replace('ı', 'i').Replace('²', '2').Replace('³', '3').Normalize(NormalizationForm.FormD)
        .Where(c => char.IsLetterOrDigit(c) || c == '%').Select(char.ToLowerInvariant));

    public static string Word(ExcelKind kind, string value, bool english) => Words.Where(w => w.Kind == kind && w.Value == value).Select(w => english ? w.En : w.Tr).First();
}
