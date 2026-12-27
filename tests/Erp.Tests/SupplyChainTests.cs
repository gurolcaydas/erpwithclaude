using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Erp.Tests;

public sealed class SupplyChainServer : ErpServer { protected override string Prefix => "supply_"; }

/// <summary>Shelves, deliveries in parts, subcontractors, versions of the parts list, purchase approval and the sales forecast, through the API.</summary>
public class SupplyChainTests(SupplyChainServer server) : IClassFixture<SupplyChainServer>
{
    private static readonly DateOnly Today = ErpServer.Today;
    private static readonly object Truck = new { leavesAt = "2027-01-04T14:00:00", carrierName = "", carrierTaxNumber = "", driverFirstName = "Ali", driverLastName = "Deneme", driverId = "10000000146", plate = "16 ABC 123" };
    private static readonly object Billing = new { exchangeRate = 1, dueDate = Today.AddDays(30), mode = "Road", note = "" };

    private static async Task<JsonElement> Get(HttpClient c, string path) => await c.GetFromJsonAsync<JsonElement>("/api" + path);
    private static async Task<JsonElement> Post(HttpClient c, string path, object body)
    {
        var r = await c.PostAsJsonAsync("/api" + path, body);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{path}: {(int)r.StatusCode} {text}");
        return text == "" ? default : JsonSerializer.Deserialize<JsonElement>(text);
    }
    private static async Task Put(HttpClient c, string path, object body)
    {
        var r = await c.PutAsJsonAsync("/api" + path, body);
        Assert.True(r.IsSuccessStatusCode, $"{path}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }
    private static async Task<string?> Refused(HttpClient c, string path, object body) => (await (await c.PostAsJsonAsync("/api" + path, body)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
    private static int Id(JsonElement e, string field = "id") => e.GetProperty(field).GetInt32();
    private static decimal Number(JsonElement e, string field) => e.GetProperty(field).GetDecimal();
    private static string? Text(JsonElement e, string field) => e.GetProperty(field).GetString();
    private static JsonElement Find(JsonElement list, string field, string value) => list.EnumerateArray().Single(x => x.GetProperty(field).GetString() == value);
    private static JsonElement Find(JsonElement list, int id) => list.EnumerateArray().Single(x => Id(x) == id);
    private static async Task<JsonElement> Item(HttpClient c, string code) => Find(await Get(c, "/items"), "code", code);

    private static async Task<int> NewOrder(HttpClient c, string item, decimal quantity, decimal price) => Id(await Post(c, "/orders", new
    {
        customerId = Id(Find(await Get(c, "/customers"), "name", "Örnek Belediye")), itemId = Id(await Item(c, item)), quantity, unitPrice = price, currency = "TRY", requestedDate = Today.AddDays(200), deliveryDays = 1,
        penaltyPctPerDay = 0, penaltyCapPct = 0, terms = "EXW", originCharges = 0, freight = 0, insurance = 0, importDutyPct = 0, importFees = 0,
    }));

    private static async Task<Dictionary<int, decimal>> Places(HttpClient c, int item) =>
        (await Get(c, "/stock-places")).EnumerateArray().Where(x => Id(x, "itemId") == item).GroupBy(x => Id(x, "placeId")).ToDictionary(g => g.Key, g => g.Sum(x => Number(x, "quantity")));

    [Fact]
    public async Task Goods_move_between_shelves_and_a_count_corrects_only_what_was_counted()
    {
        var warehouse = await server.SignIn("warehouse");
        var saddle = await Item(warehouse, "SADDLE");
        var (item, home) = (Id(saddle), Id(saddle, "homePlaceId"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("sales")).PostAsJsonAsync("/api/transfers", new { itemId = item, quantity = 1, fromPlaceId = home, toPlaceId = 1 })).StatusCode);

        var second = Id(await Post(warehouse, "/warehouses", new { code = "test", name = "Deneme", nameEn = "" }));
        var shelf = Id(await Post(warehouse, $"/warehouses/{second}/places", new { code = "x-1" }));
        Assert.Equal("code_taken", await Refused(warehouse, $"/warehouses/{second}/places", new { code = "X-1" }));
        Assert.Equal("stock_short", await Refused(warehouse, "/transfers", new { itemId = item, quantity = 31, fromPlaceId = home, toPlaceId = shelf }));
        await Post(warehouse, "/transfers", new { itemId = item, quantity = 12, fromPlaceId = home, toPlaceId = shelf });
        var places = await Places(warehouse, item);
        Assert.Equal((18, 12, 30), (places[home], places[shelf], Number(await Item(warehouse, "SADDLE"), "onHand")));
        var transfer = (await Get(warehouse, "/transfers"))[0];
        Assert.Equal((home, shelf, 12), (Id(transfer, "from"), Id(transfer, "to"), Number(transfer, "quantity")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await warehouse.PutAsJsonAsync($"/api/places/{shelf}", new { code = "X-1", active = false })).StatusCode); // goods lie on it

        // Counted 11 of 12. Then 2 leave before the count is finished, which must not look like a loss.
        var sheet = Id(await Post(warehouse, "/counts", new { warehouseId = second }));
        Assert.Equal("count_open", await Refused(warehouse, "/counts", new { warehouseId = second }));
        var line = (await Get(warehouse, $"/counts/{sheet}")).GetProperty("lines").EnumerateArray().Single();
        await Put(warehouse, $"/counts/{sheet}", new[] { new { id = Id(line), counted = 11 } });
        await Post(warehouse, "/transfers", new { itemId = item, quantity = 2, fromPlaceId = shelf, toPlaceId = home });
        var bar = Id(await Item(warehouse, "HANDLEBAR"));
        await Post(warehouse, $"/counts/{sheet}/lines", new { itemId = bar, placeId = shelf, counted = 3 }); // found, nobody wrote it down
        await Post(warehouse, $"/counts/{sheet}/finish", new { });
        places = await Places(warehouse, item);
        Assert.Equal((20, 9), (places[home], places[shelf]));
        Assert.Equal(3, (await Places(warehouse, bar))[shelf]);
        Assert.Equal("count_closed", await Refused(warehouse, $"/counts/{sheet}/finish", new { }));
        Assert.True((await warehouse.GetAsync($"/api/counts/{sheet}/document.pdf")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task An_order_ships_in_parts_and_every_delivery_gets_its_own_invoice()
    {
        var admin = await server.SignIn("admin");
        var wheel = Id(await Item(admin, "WHEEL-R"));
        var order = await NewOrder(admin, "WHEEL-R", 10, 1000);
        async Task<JsonElement> Order() => Find(await Get(admin, "/orders"), order);

        Assert.Equal("delivery_quantity", await Refused(admin, $"/orders/{order}/deliver", Truck.With("quantity", 11)));
        var first = Id(await Post(admin, $"/orders/{order}/deliver", Truck.With("quantity", 4)));
        Assert.Equal((4, JsonValueKind.Null), (Number(await Order(), "deliveredQuantity"), (await Order()).GetProperty("deliveredOn").ValueKind));
        var planned = (await Get(admin, "/plan")).GetProperty("plan").GetProperty("orders").EnumerateArray().Single(o => Id(o, "orderId") == order);
        Assert.Equal(6, Number(planned, "quantity"));
        var second = Id(await Post(admin, $"/orders/{order}/deliver", Truck)); // the rest
        Assert.Equal("2027-01-04", Text(await Order(), "deliveredOn"));
        Assert.Equal(10, Number(await Item(admin, "WHEEL-R"), "onHand"));

        await Post(admin, $"/orders/{order}/despatches/{second}/invoice", Billing);
        await Post(admin, $"/orders/{order}/despatches/{first}/invoice", Billing);
        var (documents, number) = (await Get(admin, "/edocuments"), Text(await Order(), "number"));
        // 4 and 6 wheels at 1,000 plus 20% KDV.
        Assert.Equal([4800, 7200], documents.GetProperty("invoices").EnumerateArray().Where(i => Text(i, "order") == number).Select(i => Number(i, "total")).Order());
        Assert.Equal([4, 6], documents.GetProperty("despatches").EnumerateArray().Where(d => Text(d, "order") == number).Select(d => Number(d, "quantity")).Order());

        // A credit for returned goods is spread over both invoices.
        await Post(admin, "/returns", new { orderId = order, quantity = 5, reason = "Yanlış ürün", customerDocument = "", lots = Array.Empty<object>() });
        var given = Find(await Get(admin, "/returns"), "order", number!);
        Assert.Equal(6000, Number(given.GetProperty("invoice"), "share"));
    }

    [Fact]
    public async Task Undoing_one_delivery_leaves_the_others_and_the_rest_can_be_cancelled()
    {
        var admin = await server.SignIn("admin");
        var order = await NewOrder(admin, "WHEEL-F", 9, 1000);
        var before = Number(await Item(admin, "WHEEL-F"), "onHand");
        await Post(admin, $"/orders/{order}/deliver", Truck.With("quantity", 3));
        var second = Id(await Post(admin, $"/orders/{order}/deliver", Truck.With("quantity", 2)));
        await Post(admin, $"/despatches/{second}/cancel", new { reason = "Araç gelmedi" });
        Assert.Equal(before - 3, Number(await Item(admin, "WHEEL-F"), "onHand"));
        Assert.Equal(3, Number(Find(await Get(admin, "/orders"), order), "deliveredQuantity"));

        await Post(admin, $"/orders/{order}/cancel", new { quantity = 6, reason = "Artık gerekmiyor", charges = Array.Empty<object>() });
        var left = Find(await Get(admin, "/orders"), order);
        Assert.Equal((3, "2027-01-04"), (Number(left, "quantity"), Text(left, "deliveredOn")));
    }

    [Fact]
    public async Task Pieces_at_a_subcontractor_come_back_into_the_job_with_their_real_cost()
    {
        var admin = await server.SignIn("admin");
        await Post(admin, $"/items/{Id(await Item(admin, "FRAME-W"))}/count", new { counted = 10, reason = "Deneme" });
        var job = Id(await Post(admin, "/jobs", new { itemId = Id(await Item(admin, "FRAME-P")), quantity = 10, start = Today, madeFor = "" }));
        var ready = (await Get(admin, "/subcontracts")).GetProperty("ready").EnumerateArray().Single(r => Id(r) == job);
        Assert.Equal((10, 110), (Number(ready, "quantity"), Number(ready, "unitPrice")));
        object Send(decimal quantity, decimal price) => new { jobStepId = Id(ready, "jobStepId"), supplierId = Id(ready, "supplierId"), quantity, unitPrice = price, currency = "TRY", dueOn = Today.AddDays(3) };

        var a = Id(await Post(admin, "/subcontracts", Send(6, 120)));
        Assert.Equal(0, Number(await Item(admin, "FRAME-W"), "onHand")); // parts for the whole job left the stock
        Assert.Equal("subcontract_quantity", await Refused(admin, "/subcontracts", Send(5, 120)));
        var b = Id(await Post(admin, "/subcontracts", Send(4, 100)));
        Assert.Equal("subcontract_open", await Refused(admin, $"/jobs/{job}/steps/{Id(ready, "jobStepId")}/finish", new { quantity = 10 }));

        Assert.False((await Post(admin, $"/subcontracts/{a}/receive", new { good = 5, scrap = 1 })).GetProperty("stepFinished").GetBoolean());
        await Post(admin, $"/subcontracts/{b}/receive", new { good = 1, scrap = 0 });
        Assert.True((await Post(admin, $"/subcontracts/{b}/receive", new { good = 3, scrap = 0 })).GetProperty("stepFinished").GetBoolean());
        var step = Find(await Get(admin, "/jobs"), job).GetProperty("steps")[0];
        Assert.Equal(9, Number(step, "goodQuantity"));
        // 6 at 120 and 4 at 100. The spoiled one is charged too.
        Assert.Equal(1120, Number((await Get(admin, $"/jobs/{job}/cost")).GetProperty("actual"), "subcontract"));

        // The work shows up as something the supplier may bill.
        var open = (await Get(admin, "/money")).GetProperty("toBill").EnumerateArray().Where(x => x.GetProperty("subcontractId").ValueKind == JsonValueKind.Number).ToDictionary(x => Id(x, "subcontractId"), x => Number(x, "net"));
        Assert.Equal((720, 400), (open[a], open[b]));
        Assert.True((await admin.GetAsync($"/api/subcontracts/{a}/document.pdf")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_future_version_waits_for_its_day_and_a_used_one_cannot_change()
    {
        var admin = await server.SignIn("admin");
        var (wheel, spoke) = (Id(await Item(admin, "WHEEL-R")), Id(await Item(admin, "SPOKE")));
        Assert.Equal("bom_version_past", await Refused(admin, $"/items/{wheel}/bom-versions", new { validFrom = Today.AddDays(-1), note = "" }));
        var next = Id(await Post(admin, $"/items/{wheel}/bom-versions", new { validFrom = Today.AddDays(30), note = "32 tel" }));
        async Task<JsonElement> Spoke(string query) => (await Get(admin, $"/items/{wheel}/bom{query}")).GetProperty("tree").GetProperty("components").EnumerateArray().Single(c => Id(c, "itemId") == spoke);
        await Put(admin, $"/bom-lines/{Id(await Spoke($"?versionId={next}"), "bomLineId")}", new { quantity = 32, scrapPct = 2 });
        Assert.Equal((36, 32), (Number(await Spoke(""), "quantityPerParent"), Number(await Spoke($"?versionId={next}"), "quantityPerParent")));

        var early = Id(await Post(admin, "/jobs", new { itemId = wheel, quantity = 2, start = Today, madeFor = "" }));
        var late = Id(await Post(admin, "/jobs", new { itemId = wheel, quantity = 2, start = Today.AddDays(40), madeFor = "" }));
        var jobs = await Get(admin, "/jobs");
        Assert.Equal((1, 2), (Id(Find(jobs, early), "bomVersion"), Id(Find(jobs, late), "bomVersion")));

        var versions = (await Get(admin, $"/items/{wheel}/bom-versions")).EnumerateArray().ToList();
        Assert.Equal((false, true), (versions[0].GetProperty("current").GetBoolean(), versions[1].GetProperty("current").GetBoolean()));
        var change = versions[0].GetProperty("changes").EnumerateArray().Single();
        Assert.Equal((36, 32), (Number(change, "oldQuantity"), Number(change, "newQuantity")));
        var line = Id(await Spoke($"?versionId={next}"), "bomLineId");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync($"/api/bom-lines/{line}", new { quantity = 30, scrapPct = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/bom-versions/{next}")).StatusCode);
    }

    [Fact]
    public async Task A_large_purchase_waits_for_somebody_with_a_high_enough_limit()
    {
        var (planning, supply, finance) = (await server.SignIn("planning"), await server.SignIn("supplychain"), await server.SignIn("finance"));
        var hub = Id(await Item(planning, "HUB-R"));
        var suppliers = (await Get(planning, "/meta")).GetProperty("suppliers");
        var (sea, road) = (Find(suppliers, "code", "S-SHA"), Find(suppliers, "code", "S-GER"));
        object Quote(JsonElement s, string currency, decimal price, decimal quantity) => new { supplierId = Id(s), routeId = Id(s.GetProperty("routes")[0]), currency, leadTimeDays = 10, note = "", lines = new[] { new { itemId = hub, quantity, unitPrice = price } } };

        // More than the buyer may decide alone: 1,000 × 8 USD × 45 = 360,000 TRY.
        Assert.Equal("purchase_needs_approval", await Refused(supply, "/purchases", new { supplierId = Id(sea), routeId = Id(sea.GetProperty("routes")[0]), lines = new[] { new { itemId = hub, quantity = 1000, @for = Array.Empty<object>() } } }));
        var request = Id(await Post(planning, "/purchase-requests", new { reason = "Bahar", lines = new[] { new { itemId = hub, quantity = 1000, @for = Array.Empty<object>() } } }));
        Assert.Equal(HttpStatusCode.Forbidden, (await planning.PostAsJsonAsync($"/api/purchase-requests/{request}/offers", Quote(sea, "USD", 8, 1000))).StatusCode);
        Assert.Equal("offer_invalid", await Refused(supply, $"/purchase-requests/{request}/offers", Quote(sea, "USD", 8, 900)));
        var cheap = Id(await Post(supply, $"/purchase-requests/{request}/offers", Quote(sea, "USD", 8, 1000)));
        Assert.Equal("offer_duplicate", await Refused(supply, $"/purchase-requests/{request}/offers", Quote(sea, "USD", 7, 1000)));
        var listed = Id(await Post(supply, $"/purchase-requests/{request}/offers/from-prices", new { supplierId = Id(road), routeId = Id(road.GetProperty("routes")[0]) }));
        async Task<JsonElement> Now(HttpClient c) => Find((await Get(c, "/purchase-requests")).GetProperty("requests"), request);
        // Goods 360,000. Freight 1,000 × 0.4 kg × 0.6 USD = 10,800 and insurance 0.5% = 1,800. Duty 8% of 372,600 = 29,808. Forwarding 15,750 and customs 9,000.
        Assert.Equal((360000, 427158), (Number(Find((await Now(supply)).GetProperty("offers"), cheap).GetProperty("cost"), "goodsTry"), Number(Find((await Now(supply)).GetProperty("offers"), cheap).GetProperty("cost"), "landedTry")));

        Assert.Equal(858000, Number(Find((await Now(supply)).GetProperty("offers"), listed).GetProperty("cost"), "goodsTry")); // 16.50 EUR in the price list × 52

        Assert.Equal("Waiting", Text(await Post(supply, $"/purchase-requests/{request}/submit", new { offerId = cheap, note = "En ucuz" }), "status"));
        Assert.Equal("approval_limit", await Refused(supply, $"/purchase-requests/{request}/approve", new { note = "" }));
        Assert.Equal("request_state", await Refused(supply, $"/purchase-requests/{request}/order", new { }));
        Assert.True((await Now(finance)).GetProperty("canDecide").GetBoolean());
        Assert.Equal("reason_missing", await Refused(finance, $"/purchase-requests/{request}/reject", new { note = " " }));
        await Post(finance, $"/purchase-requests/{request}/reject", new { note = "Önce pazarlık edin" });
        Assert.Equal("Open", Text(await Now(supply), "status"));
        await Post(supply, $"/purchase-requests/{request}/submit", new { offerId = cheap });
        await Post(finance, $"/purchase-requests/{request}/approve", new { note = "" });
        var number = Text(await Post(supply, $"/purchase-requests/{request}/order", new { }), "number")!;
        var line = Find(await Get(supply, "/purchases"), "number", number).GetProperty("lines")[0];
        Assert.Equal((1000, 8), (Number(line, "quantity"), Number(line, "unitPrice")));
        Assert.Equal(["Submitted", "Rejected", "Submitted", "Approved"], (await Now(supply)).GetProperty("decisions").EnumerateArray().Select(d => Text(d, "kind")!));
        Assert.True((await supply.GetAsync($"/api/purchase-requests/{request}/document.pdf?supplierId={Id(sea)}")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task The_forecast_makes_the_plan_buy_slow_parts_early()
    {
        var (sales, planning) = (await server.SignIn("sales"), await server.SignIn("planning"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).PutAsJsonAsync("/api/forecast", new { itemId = 1, months = Array.Empty<object>() })).StatusCode);
        var (cargo, hub) = (Id(await Item(planning, "BIKE-CARGO")), Id(await Item(planning, "HUB-F")));
        async Task<decimal> Expected() => (await Get(planning, "/plan")).GetProperty("plan").GetProperty("purchases").EnumerateArray().Where(p => Id(p, "itemId") == hub).SelectMany(p => p.GetProperty("pegs").EnumerateArray())
            .Where(p => Text(p, "orderNumber") == "FORECAST").Sum(p => Number(p, "quantity"));
        var before = await Expected();
        await Put(sales, "/forecast", new { itemId = cargo, months = new[] { new { month = "2027-12-01", quantity = 400 } } });
        Assert.Equal(before + 800, await Expected()); // two front wheels for each cargo bike
        var row = (await Get(planning, "/forecast")).GetProperty("items").EnumerateArray().Single(i => Id(i, "itemId") == cargo);
        Assert.Equal(400, Number(row.GetProperty("months")[11], "quantity"));
        await Put(sales, "/forecast", new { itemId = cargo, months = new[] { new { month = "2027-12-01", quantity = 0 } } });
        Assert.Equal(before, await Expected());
    }
}
