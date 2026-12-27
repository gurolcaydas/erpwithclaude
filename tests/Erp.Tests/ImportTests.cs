using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Erp.Api;

namespace Erp.Tests;

public class ExcelNumberTests
{
    [Theory]
    [InlineData("12", 12)]
    [InlineData("12,5", 12.5)]
    [InlineData("12.5", 12.5)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("1 234,56", 1234.56)]
    [InlineData("0,125", 0.125)]
    [InlineData("-3,5", -3.5)]
    public void Reads_numbers_typed_as_text(string text, double expected) => Assert.Equal((decimal)expected, ExcelReader.Typed(text));

    [Theory]
    [InlineData("1.250")] // 1250 in Türkiye, 1.25 in England
    [InlineData("1,250")]
    [InlineData("1.2.3")]
    [InlineData("12 adet")]
    [InlineData("1,23.45")]
    public void Refuses_to_guess(string text) => Assert.Null(ExcelReader.Typed(text));
}

/// <summary>Uses its own codes, so the demo factory stays as the other tests expect it.</summary>
public partial class ApiTests
{
    private static async Task<JsonElement> Import(HttpClient client, byte[] file, bool save = false)
    {
        var answer = await client.PostAsync("/api/import" + (save ? "?save=true" : ""), new ByteArrayContent(file));
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Fills the downloaded empty file. A row is written as "column=value" pairs with the key of the column.</summary>
    private static async Task<byte[]> Filled(HttpClient client, string lang, params (string Sheet, object[][] Rows)[] sheets)
    {
        using var book = new XLWorkbook(new MemoryStream(await client.GetByteArrayAsync($"/api/import/file.xlsx?lang={lang}")));
        foreach (var (key, rows) in sheets)
        {
            var sheet = ExcelSheets.All.Single(s => s.Key == key);
            var page = book.Worksheet(sheet.Title(lang == "en"));
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < rows[r].Length; c += 2)
                {
                    var cell = page.Cell(r + 2, Array.FindIndex(sheet.Columns, x => x.Key == (string)rows[r][c]) + 1);
                    if (rows[r][c + 1] is DateTime) cell.Style.DateFormat.Format = "d.mm.yyyy"; // pasted cells bring their own format
                    cell.Value = XLCellValue.FromObject(rows[r][c + 1]);
                }
        }
        return Bytes(book);
    }

    private static byte[] Bytes(XLWorkbook book)
    {
        var stream = new MemoryStream(); // stays open, because the workbook reads from it when it is saved again
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static int[] Counts(JsonElement report, string sheet)
    {
        var s = report.GetProperty("sheets").EnumerateArray().Single(x => x.GetProperty("sheet").GetString() == sheet);
        return [s.GetProperty("added").GetInt32(), s.GetProperty("changed").GetInt32(), s.GetProperty("same").GetInt32()];
    }

    private static string[] Problems(JsonElement report) => report.GetProperty("problems").EnumerateArray().Select(p => $"{p.GetProperty("sheet")} {p.GetProperty("row")} {p.GetProperty("column")} {p.GetProperty("code")}").ToArray();

    [Theory]
    [InlineData("tr")]
    [InlineData("en")]
    public async Task The_erp_understands_its_own_file_and_finds_nothing_new(string lang)
    {
        var admin = await server.SignIn("admin");
        var report = await Import(admin, await admin.GetByteArrayAsync($"/api/import/file.xlsx?lang={lang}&data=true"));
        Assert.Empty(Problems(report));
        Assert.Empty(report.GetProperty("ignored").EnumerateArray());
        Assert.Equal(ExcelSheets.All.Length, report.GetProperty("sheets").GetArrayLength());
        foreach (var s in ExcelSheets.All)
        {
            var counts = Counts(report, s.Key);
            Assert.True(counts is [0, 0, > 0], $"{s.Key}: {string.Join(", ", counts)}");
        }
    }

    [Fact]
    public async Task Only_an_administrator_imports()
    {
        var planning = await server.SignIn("planning");
        Assert.Equal(HttpStatusCode.Forbidden, (await planning.PostAsync("/api/import", new ByteArrayContent([1]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await planning.GetAsync("/api/import/file.xlsx?data=true")).StatusCode);
    }

    [Fact]
    public async Task A_new_product_is_previewed_saved_and_updated()
    {
        var admin = await server.SignIn("admin");
        var file = await Filled(admin, "tr",
            ("departments", [["code", "xl-dep", "name", "Montaj"]]),
            ("suppliers", [["code", "XL-S1", "name", "Deneme Metal", "city", "Konya", "country", "Türkiye", "mode", "Kara", "transitDays", 2],
                ["code", "XL-S2", "name", "Sample Parts", "city", "Ningbo", "country", "China", "mode", "Deniz", "terms", "FOB", "transitDays", 40, "currency", "USD", "freightPerKg", 0.5],
                ["code", "XL-S2", "mode", "Hava", "terms", "FOB", "transitDays", 5, "currency", "USD"]]),
            ("items", [["code", "XL-LAMP", "name", "Lamba", "type", "Üretilen", "department", "XL-DEP", "customsCode", "940511000000"],
                ["code", "00123", "name", "Gövde", "type", "Satın alınan"],
                ["code", "XL-WIRE", "name", "Kablo", "type", "SATIN ALINAN", "unit", "mt", "purchaseUnit", "kg", "purchaseToStock", 20]]),
            ("bom", [["parent", "XL-LAMP", "component", "00123", "quantity", 1], ["parent", "XL-LAMP", "component", "xl-wire", "quantity", "1,5", "scrap", 5]]),
            ("purchasePrices", [["item", "00123", "supplier", "XL-S1", "leadDays", 3, "price", 100],
                ["item", "00123", "supplier", "XL-S1", "from", 50, "price", 90],
                ["item", "00123", "supplier", "XL-S2", "leadDays", 15, "price", 1.8, "currency", "USD", "mode", "Hava", "inPlan", "Evet"],
                ["item", "XL-WIRE", "supplier", "XL-S1", "leadDays", 4, "price", 200, "currency", "TL"]]),
            ("salesPrices", [["item", "XL-LAMP", "price", 450]]),
            ("stock", [["item", "00123", "counted", 12], ["item", "XL-WIRE", "counted", 30.5]]));

        var preview = await Import(admin, file);
        Assert.Empty(Problems(preview));
        Assert.False(preview.GetProperty("saved").GetBoolean());
        Assert.DoesNotContain((await Get(admin, "/items")).EnumerateArray(), i => i.GetProperty("code").GetString() == "XL-LAMP"); // a preview saves nothing

        var saved = await Import(admin, file, save: true);
        Assert.True(saved.GetProperty("saved").GetBoolean());
        Assert.Equal(preview.GetProperty("sheets").ToString(), saved.GetProperty("sheets").ToString());
        Assert.Equal([3, 0, 0], Counts(saved, "suppliers"));
        Assert.Equal([4, 0, 0], Counts(saved, "purchasePrices"));

        var items = (await Get(admin, "/items")).EnumerateArray().ToDictionary(i => i.GetProperty("code").GetString()!);
        Assert.Equal(12, items["00123"].GetProperty("onHand").GetDecimal());
        Assert.Equal(("m", false, "kg", 20m), (items["XL-WIRE"].GetProperty("stockUnit").GetString(), items["XL-WIRE"].GetProperty("wholeUnits").GetBoolean(), items["XL-WIRE"].GetProperty("purchaseUnit").GetString(), items["XL-WIRE"].GetProperty("purchaseToStock").GetDecimal()));
        var lamp = items["XL-LAMP"].GetProperty("id").GetInt32();
        var body = items["00123"].GetProperty("id").GetInt32();
        Assert.Equal(2, (await Get(admin, $"/items/{lamp}/bom")).GetProperty("tree").GetProperty("components").GetArrayLength());
        var suppliers = (await Get(admin, "/meta")).GetProperty("suppliers").EnumerateArray().ToDictionary(s => s.GetProperty("code").GetString()!);
        Assert.Equal("DAP", suppliers["XL-S1"].GetProperty("routes")[0].GetProperty("terms").GetString());
        Assert.Equal(2, suppliers["XL-S2"].GetProperty("routes").GetArrayLength());
        var inPlan = (await Get(admin, $"/items/{body}/card")).GetProperty("suppliers").EnumerateArray().Single(s => s.GetProperty("preferred").GetBoolean());
        Assert.Equal(suppliers["XL-S2"].GetProperty("id").GetInt32(), inPlan.GetProperty("supplierId").GetInt32());
        Assert.Equal(suppliers["XL-S2"].GetProperty("routes").EnumerateArray().Single(r => r.GetProperty("mode").GetString() == "Air").GetProperty("id").GetInt32(), inPlan.GetProperty("preferredRouteId").GetInt32());

        // The same file again changes nothing.
        var again = await Import(admin, file, save: true);
        Assert.All(again.GetProperty("sheets").EnumerateArray(), s => Assert.Equal((0, 0), (s.GetProperty("added").GetInt32(), s.GetProperty("changed").GetInt32())));

        // Empty cells keep what is there, and the other supplier takes over the plan.
        var update = await Import(admin, await Filled(admin, "en",
            ("items", [["code", "00123", "weight", 0.4]]),
            ("bom", [["parent", "XL-LAMP", "component", "XL-WIRE", "quantity", 2]]),
            ("purchasePrices", [["item", "00123", "supplier", "XL-S1", "price", 110, "inPlan", "Yes"]]),
            ("stock", [["item", "00123", "counted", 7]])), save: true);
        Assert.Empty(Problems(update));
        Assert.True(update.GetProperty("saved").GetBoolean());
        foreach (var sheet in (string[])["items", "bom", "purchasePrices", "stock"]) Assert.Equal([0, 1, 0], Counts(update, sheet));
        var after = (await Get(admin, "/items")).EnumerateArray().Single(i => i.GetProperty("code").GetString() == "00123");
        Assert.Equal(("Gövde", 0.4m, 7m), (after.GetProperty("name").GetString(), after.GetProperty("weightKg").GetDecimal(), after.GetProperty("onHand").GetDecimal()));
        var card = await Get(admin, $"/items/{body}/card");
        Assert.Equal(suppliers["XL-S1"].GetProperty("id").GetInt32(), card.GetProperty("suppliers").EnumerateArray().Single(s => s.GetProperty("preferred").GetBoolean()).GetProperty("supplierId").GetInt32());
        var wire = (await Get(admin, $"/items/{lamp}/bom")).GetProperty("tree").GetProperty("components").EnumerateArray().Single(c => c.GetProperty("itemId").GetInt32() == items["XL-WIRE"].GetProperty("id").GetInt32());
        Assert.Equal(2.1m, wire.GetProperty("quantity").GetDecimal()); // 2 m + 5% scrap
    }

    [Fact]
    public async Task A_parts_list_in_use_gets_a_new_version_and_the_shelf_stays()
    {
        var admin = await server.SignIn("admin");
        await Import(admin, await Filled(admin, "en",
            ("departments", [["code", "XV", "name", "Sürüm", "nameEn", "Version"]]),
            ("items", [["code", "XV-A", "name", "Ürün", "nameEn", "Product", "type", "Make", "department", "XV", "unit", "adet"], ["code", "XV-P", "name", "Parça", "nameEn", "Part", "type", "Buy", "unit", "adet"], ["code", "XV-Q", "name", "Parça 2", "nameEn", "Part 2", "type", "Buy", "unit", "adet"]]),
            ("bom", [["parent", "XV-A", "component", "XV-P", "quantity", 2]])), save: true);
        async Task<JsonElement> Item(string code) => (await Get(admin, "/items")).EnumerateArray().Single(i => i.GetProperty("code").GetString() == code);
        var product = await Item("XV-A");
        var id = product.GetProperty("id").GetInt32();
        var place = (await Get(admin, "/meta")).GetProperty("warehouses")[0].GetProperty("places").EnumerateArray().First(p => p.GetProperty("code").GetString() != "").GetProperty("id").GetInt32();
        var withPlace = JsonSerializer.Deserialize<Dictionary<string, object?>>(product.GetRawText())!;
        withPlace["homePlaceId"] = place;
        (await admin.PutAsJsonAsync($"/api/items/{id}", withPlace)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/jobs", new { itemId = id, quantity = 5, start = (await Get(admin, "/meta")).GetProperty("today").GetString(), madeFor = "" })).EnsureSuccessStatusCode();

        var update = await Import(admin, await Filled(admin, "en", ("items", [["code", "XV-A", "weight", 3]]),
            ("bom", [["parent", "XV-A", "component", "XV-P", "quantity", 4], ["parent", "XV-A", "component", "XV-Q", "quantity", 1]])), save: true);
        Assert.Empty(Problems(update));
        Assert.Equal([1, 1, 0], Counts(update, "bom"));

        Assert.Equal(place, (await Item("XV-A")).GetProperty("homePlaceId").GetInt32());
        // Both rows went into one new version. The job keeps the old one with 2 pieces.
        var versions = (await Get(admin, $"/items/{id}/bom-versions")).EnumerateArray().ToList();
        Assert.Equal(2, versions.Count);
        Assert.Single(versions[1].GetProperty("jobs").EnumerateArray());
        var old = (await Get(admin, $"/items/{id}/bom?versionId={versions[1].GetProperty("id").GetInt32()}")).GetProperty("tree").GetProperty("components");
        Assert.Equal(2, Assert.Single(old.EnumerateArray()).GetProperty("quantity").GetDecimal());
        Assert.Equal(2, (await Get(admin, $"/items/{id}/bom")).GetProperty("tree").GetProperty("components").GetArrayLength());
    }

    [Fact]
    public async Task Every_problem_is_listed_with_its_row_and_nothing_is_saved()
    {
        var admin = await server.SignIn("admin");
        var file = await Filled(admin, "en",
            ("suppliers", [["code", "XB-S1", "name", "Abroad", "city", "Milano", "country", "Italy", "mode", "Road", "transitDays", 6]]),
            ("items", [["code", "XB-GOOD", "name", "Good part", "type", "Bought"],
                ["code", "XB-NONAME", "type", "Bought"],
                ["code", "XB-MADE", "name", "No department", "type", "Made here"],
                ["code", "XB-GOOD", "name", "Twice", "type", "Bought"],
                ["code", new DateTime(2027, 2, 1), "name", "Was 1-2", "type", "Bought"],
                ["code", "XB-NUM", "name", "Unclear", "type", "Bought", "weight", "1.250"],
                ["code", "RIM-28", "unit", "kg"],
                ["code", "XB-A", "name", "A", "type", "Made here", "department", "MAIN"],
                ["code", "XB-B", "name", "B", "type", "Made here", "department", "MAIN"]]),
            ("bom", [["parent", "XB-A", "component", "XB-B", "quantity", 1], ["parent", "XB-B", "component", "XB-A", "quantity", 1],
                ["parent", "XB-A", "component", "NOWHERE", "quantity", 1], ["parent", "XB-A", "component", "XB-NONAME", "quantity", 1], ["parent", "XB-GOOD", "component", "XB-A", "quantity", 1]]),
            ("purchasePrices", [["item", "XB-GOOD", "supplier", "S-IST", "leadDays", 3, "price", 5, "currency", "GBP"], ["item", "XB-A", "supplier", "S-IST", "leadDays", 3, "price", 5]]),
            ("stock", [["item", "XB-GOOD", "counted", 2.5], ["item", "XB-GOOD", "counted", 3]]));
        var report = await Import(admin, file, save: true);
        Assert.Equal([
            "suppliers 2 terms import_required",
            "items 3 name import_required", "items 4 department import_required", "items 5 code import_twice", "items 6 code import_became_date", "items 7 weight import_number", "items 8  unit_in_use",
            "bom 3 component bom_loop", "bom 4 component import_unknown", "bom 6 parent bom_parent", // row 5 is quiet: its part is already listed above
            "purchasePrices 2  currency_unknown", "purchasePrices 3 item item_not_bought",
            // The row that was wrong stays the only one counted, so the second one is a repeat.
            "stock 2 counted import_whole", "stock 3 item import_twice"], Problems(report));
        Assert.False(report.GetProperty("saved").GetBoolean());
        Assert.DoesNotContain((await Get(admin, "/items")).EnumerateArray(), i => i.GetProperty("code").GetString()!.StartsWith("XB-"));
    }

    [Fact]
    public async Task Other_files_and_columns_are_explained()
    {
        var admin = await server.SignIn("admin");
        async Task<string?> Refused(byte[] file)
        {
            var answer = await admin.PostAsync("/api/import", new ByteArrayContent(file));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.StatusCode);
            return await Problem(answer);
        }
        Assert.Equal("import_not_excel", await Refused("not a workbook"u8.ToArray()));
        using var other = new XLWorkbook();
        other.AddWorksheet("Sheet1").Cell(1, 1).Value = "Hello";
        Assert.Equal("import_no_sheets", await Refused(Bytes(other)));

        using var book = new XLWorkbook();
        book.AddWorksheet("Sheet1").Cell(1, 1).Value = "Hello";
        var page = book.AddWorksheet("STOK");
        page.Cell(1, 1).Value = "Sayım 2027"; // a heading above the titles, other order, and a column of their own
        (page.Cell(2, 1).Value, page.Cell(2, 2).Value, page.Cell(2, 3).Value) = ("Raf", "ELDEKİ MİKTAR", "parca kodu");
        (page.Cell(3, 1).Value, page.Cell(3, 2).FormulaA1, page.Cell(3, 3).Value) = ("A-1", "20+30", "SADDLE");
        Assert.Equal(["stock 3 counted import_formula"], Problems(await Import(admin, Bytes(book)))); // written by a program that does not calculate
        using var calculated = new MemoryStream();
        book.SaveAs(calculated, validate: true, evaluateFormulae: true); // as Excel does, the result is saved with the formula
        var report = await Import(admin, calculated.ToArray());
        Assert.Empty(Problems(report));
        Assert.Equal([0, 1, 0], Counts(report, "stock"));
        Assert.Equal(["Sheet1", "STOK: Raf"], report.GetProperty("ignored").EnumerateArray().Select(x => x.GetString()));
    }
}
