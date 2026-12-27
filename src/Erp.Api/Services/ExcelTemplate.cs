using ClosedXML.Excel;
using Erp.Api.Data;
using Erp.Core;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api;

/// <summary>Writes the file the import reads: empty, or filled with what is in the ERP now.</summary>
public class ExcelTemplate(ErpDb db, PlanningService planning)
{
    private const int CheckedRows = 5000;

    public async Task<byte[]> Write(bool english, bool withData)
    {
        using var book = new XLWorkbook();
        ReadMe(book.AddWorksheet(english ? "Read me" : "Açıklama"), english);
        foreach (var sheet in ExcelSheets.All)
        {
            var page = book.AddWorksheet(sheet.Title(english));
            for (var c = 0; c < sheet.Columns.Length; c++)
            {
                var column = sheet.Columns[c];
                var title = column.Title(english) + (column.Required ? " *" : "");
                var head = page.Cell(1, c + 1);
                head.Value = title;
                head.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml(column.Required ? "#14607A" : "#5B6875"));
                page.Column(c + 1).Width = Math.Max(14, title.Length + 3);
                // Without this, Excel drops the zeros of 00123 and turns 1-2 into a date.
                if (column.Kind == ExcelKind.Text) page.Column(c + 1).Style.NumberFormat.Format = "@";
                if (column.Kind == ExcelKind.Date) page.Column(c + 1).Style.DateFormat.Format = "dd.mm.yyyy";
                var choices = ExcelSheets.Words.Where(w => w.Kind == column.Kind).Select(w => english ? w.En : w.Tr).ToList();
                if (choices.Count > 0) page.Range(2, c + 1, CheckedRows, c + 1).CreateDataValidation().List($"\"{string.Join(',', choices)}\"", true);
            }
            page.SheetView.FreezeRows(1);
            if (!withData) continue;
            var row = 1;
            foreach (var values in await Rows(sheet.Key))
            {
                row++;
                for (var c = 0; c < sheet.Columns.Length; c++)
                {
                    if (!values.TryGetValue(sheet.Columns[c].Key, out var v) || v is null or "") continue;
                    page.Cell(row, c + 1).Value = v switch
                    {
                        decimal n => n,
                        int n => n,
                        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
                        bool b => ExcelSheets.Word(ExcelKind.YesNo, b ? "yes" : "no", english),
                        Enum e => ExcelSheets.Word(sheet.Columns[c].Kind, e.ToString(), english),
                        _ => v.ToString(),
                    };
                }
            }
        }
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static void ReadMe(IXLWorksheet page, bool english)
    {
        string[] lines = english
            ? ["Fill in the sheets you need and leave the others empty. Do not rename the sheets or the column titles.",
               "Columns with * are needed for a new record. The others may stay empty.",
               "A code that is already in the ERP is updated. An empty cell keeps what the ERP has. Nothing is ever deleted.",
               "For prices in a foreign currency, first enter its rate in the ERP under Records > Exchange and hourly rates.",
               "The ERP shows what will change before it saves. If one row has a problem, nothing is saved."]
            : ["İhtiyacınız olan sayfaları doldurun, diğerlerini boş bırakın. Sayfa ve sütun adlarını değiştirmeyin.",
               "* işaretli sütunlar yeni kayıtlar için zorunludur. Diğerleri boş kalabilir.",
               "ERP'de zaten olan bir kod güncellenir. Boş hücre, ERP'deki bilgiyi değiştirmez. Hiçbir şey silinmez.",
               "Dövizli fiyatlar için önce kuru ERP'de Kayıtlar > Kurlar ve saat ücretleri bölümüne girin.",
               "ERP kaydetmeden önce nelerin değişeceğini gösterir. Bir satırda bile sorun varsa hiçbir şey kaydedilmez."];
        var row = 0;
        foreach (var line in lines) page.Cell(++row, 1).Value = line;
        row++;
        foreach (var sheet in ExcelSheets.All)
        {
            page.Cell(++row, 1).Value = sheet.Title(english);
            page.Cell(row, 1).Style.Font.SetBold();
            page.Cell(row, 2).Value = english ? sheet.HintEn : sheet.HintTr;
            foreach (var column in sheet.Columns)
            {
                page.Cell(++row, 1).Value = "   " + column.Title(english) + (column.Required ? " *" : "");
                page.Cell(row, 2).Value = english ? column.HintEn : column.HintTr;
            }
            row++;
        }
        page.Column(1).Width = 38;
        page.Column(2).Width = 90;
    }

    private async Task<IEnumerable<Dictionary<string, object?>>> Rows(string sheet)
    {
        var today = planning.Today;
        switch (sheet)
        {
            case "departments":
                return (await db.Departments.AsNoTracking().OrderBy(d => d.Code).ToListAsync()).Select(d => new Dictionary<string, object?> { ["code"] = d.Code, ["name"] = d.Name, ["nameEn"] = d.NameEn, ["type"] = d.Type });
            case "suppliers":
                return (await db.Suppliers.AsNoTracking().Include(s => s.Routes).OrderBy(s => s.Code).ToListAsync()).SelectMany(s => s.Routes.OrderBy(r => r.Id).Cast<SupplierRoute?>().DefaultIfEmpty().Select(r =>
                {
                    var row = new Dictionary<string, object?> { ["code"] = s.Code, ["name"] = s.Name, ["city"] = s.City, ["country"] = s.Country, ["email"] = s.Email, ["paymentDays"] = s.PaymentDays };
                    if (r is not null)
                        (row["mode"], row["terms"], row["transitDays"], row["customsDays"], row["currency"], row["originCharges"], row["freightPerKg"], row["forwardingFee"], row["insurancePct"], row["customsFeeTry"]) =
                            (r.Mode, r.Terms, r.TransitDays, r.CustomsDays, r.Currency, r.OriginCharges, r.FreightPerKg, r.ForwardingFee, r.InsurancePct, r.CustomsFeeTry);
                    return row;
                }));
            case "items":
                return (await db.Items.AsNoTracking().Include(i => i.Department).OrderBy(i => i.Code).ToListAsync()).Select(i => new Dictionary<string, object?>
                {
                    ["code"] = i.Code, ["name"] = i.Name, ["nameEn"] = i.NameEn, ["type"] = i.Type, ["department"] = i.Department?.Code, ["unit"] = i.StockUnit, ["whole"] = i.WholeUnits, ["purchaseUnit"] = i.PurchaseUnit, ["purchaseToStock"] = i.PurchaseToStock,
                    ["weight"] = i.WeightKg, ["safety"] = i.SafetyStock, ["inboundDays"] = i.InboundDays, ["jobLot"] = i.JobLotSize, ["vat"] = i.VatPct, ["customsCode"] = i.CustomsCode, ["barcode"] = i.Barcode, ["tracking"] = i.Tracking, ["inspect"] = i.Inspect,
                });
            case "bom":
                var codes = await db.Items.ToDictionaryAsync(i => i.Id, i => i.Code);
                return (await db.BomVersions.AsNoTracking().Include(v => v.Lines).ToListAsync()).GroupBy(v => v.ItemId).SelectMany(g => BomService.On(g, today)?.Lines.Select(l => (Parent: codes[g.Key], Part: codes[l.ComponentId], l.Quantity, l.ScrapPct)) ?? [])
                    .OrderBy(b => b.Parent, StringComparer.Ordinal).ThenBy(b => b.Part, StringComparer.Ordinal).Select(b => new Dictionary<string, object?> { ["parent"] = b.Parent, ["component"] = b.Part, ["quantity"] = b.Quantity, ["scrap"] = b.ScrapPct });
            case "purchasePrices":
                return (await db.SupplierParts.AsNoTracking().Include(p => p.Item).Include(p => p.Supplier!.Routes).Include(p => p.Prices).OrderBy(p => p.Item!.Code).ThenByDescending(p => p.Preferred).ToListAsync())
                    .SelectMany(p => p.Prices.Where(x => x.ValidFrom <= today && (x.ValidTo is null || x.ValidTo > today)).OrderBy(x => x.MinQuantity).Select(x => new Dictionary<string, object?>
                    {
                        ["item"] = p.Item!.Code, ["supplier"] = p.Supplier!.Code, ["supplierItemCode"] = p.SupplierItemCode, ["leadDays"] = p.LeadTimeDays, ["minOrder"] = p.MinOrderQty, ["lot"] = p.LotSize, ["duty"] = p.DutyPct,
                        ["from"] = x.MinQuantity, ["price"] = x.Price, ["currency"] = x.Currency, ["lastDay"] = x.ValidTo?.AddDays(-1), ["mode"] = p.Supplier.Routes.Single(r => r.Id == p.PreferredRouteId).Mode, ["inPlan"] = p.Preferred,
                    }));
            case "salesPrices":
                return (await db.SalesPrices.AsNoTracking().Where(p => p.CustomerId == null && p.ValidFrom <= today && (p.ValidTo == null || p.ValidTo > today)).Include(p => p.Item).OrderBy(p => p.Item!.Code).ThenBy(p => p.Currency).ThenBy(p => p.MinQuantity).ToListAsync())
                    .Select(p => new Dictionary<string, object?> { ["item"] = p.Item!.Code, ["from"] = p.MinQuantity, ["price"] = p.Price, ["currency"] = p.Currency, ["lastDay"] = p.ValidTo?.AddDays(-1) });
            default:
                return (await db.Items.OrderBy(i => i.Code).Select(i => new { i.Code, Quantity = db.StockMovements.Where(m => m.ItemId == i.Id).Sum(m => m.Quantity) }).ToListAsync())
                    .Select(i => new Dictionary<string, object?> { ["item"] = i.Code, ["counted"] = i.Quantity });
        }
    }
}
