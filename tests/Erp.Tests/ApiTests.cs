using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Api;
using Erp.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Tests;

/// <summary>
/// The server on a real PostgreSQL with the demo factory, on a fixed date. The test database is dropped and rebuilt on every run.
/// Set ERP_TEST_DB to use another server; its database name must end in "_test".
/// </summary>
public class ErpServer : WebApplicationFactory<Program>
{
    public const string Password = "test-password-1";
    public static readonly DateOnly Today = new(2027, 1, 4);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connection = Environment.GetEnvironmentVariable("ERP_TEST_DB") ?? "Host=localhost;Database=erp_test;Username=erp;Password=erp";
        if (new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test") != true) throw new InvalidOperationException("The test database name must end in _test");
        connection = new NpgsqlConnectionStringBuilder(connection) { Database = Prefix + new NpgsqlConnectionStringBuilder(connection).Database }.ConnectionString;
        using (var db = new ErpDb(new DbContextOptionsBuilder<ErpDb>().UseNpgsql(connection).Options)) db.Database.EnsureDeleted();
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Erp", connection);
        builder.UseSetting("Demo:Password", Password);
        builder.UseSetting("LoginAttemptsPerMinute", "1000");
        builder.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(new FixedClock()).AddSingleton<IEDocumentGateway>(Gateway));
    }

    public FakeGateway Gateway { get; } = new();

    /// <summary>Test classes that run at the same time each need their own database.</summary>
    protected virtual string Prefix => "";

    /// <summary>Stands in for an integrator. Starts unconnected, like the real software today.</summary>
    public sealed class FakeGateway : IEDocumentGateway
    {
        public bool Connected { get; set; }
        public Func<EDocument, GatewayAnswer> Answer { get; set; } = _ => new(EDocumentStatus.Sent, "");
        public List<Guid> Sent { get; } = [];
        public Task<GatewayAnswer> Send(EDocument document, string receiverAlias, CancellationToken cancel) { Sent.Add(document.Uuid); return Task.FromResult(Answer(document)); }
        public Task<GatewayAnswer> Status(EDocument document, CancellationToken cancel) => Task.FromResult(new GatewayAnswer(EDocumentStatus.Accepted, "OK"));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Today, new TimeOnly(9, 0), TimeSpan.Zero);
    }

    public async Task<HttpClient> SignIn(string role)
    {
        var client = CreateClient();
        (await client.PostAsJsonAsync("/api/login", new { email = role + "@demo.local", password = Password })).EnsureSuccessStatusCode();
        return client;
    }
}

public partial class ApiTests(ErpServer server) : IClassFixture<ErpServer>
{
    private static async Task<JsonElement> Get(HttpClient c, string path) => await c.GetFromJsonAsync<JsonElement>("/api" + path);

    private static async Task<int> ItemId(HttpClient c, string code) =>
        (await Get(c, "/items")).EnumerateArray().Single(i => i.GetProperty("code").GetString() == code).GetProperty("id").GetInt32();

    private static async Task<string?> Problem(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    [Fact]
    public async Task Nothing_is_visible_without_signing_in()
    {
        var client = server.CreateClient();
        foreach (var path in (string[])["/dashboard", "/plan", "/items", "/orders", "/jobs", "/purchases", "/users", "/meta", "/customers", "/quotes", "/edocuments", "/logs/changes"])
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api" + path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/login", new { email = "admin@demo.local", password = "wrong" })).StatusCode);
    }

    [Fact]
    public async Task Production_creates_a_job_and_supply_chain_cannot()
    {
        var production = await server.SignIn("production");
        var job = new { itemId = await ItemId(production, "WHEEL-F"), quantity = 3, start = ErpServer.Today, madeFor = "" };
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("supplychain")).PostAsJsonAsync("/api/jobs", job)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await production.PostAsJsonAsync("/api/jobs", job)).StatusCode);
    }

    [Fact]
    public async Task Costs_and_pay_are_only_sent_to_roles_that_may_see_them()
    {
        var warehouse = await server.SignIn("warehouse");
        var order = (await Get(warehouse, "/plan")).GetProperty("plan").GetProperty("orders")[0];
        Assert.Equal(JsonValueKind.Null, order.GetProperty("cost").ValueKind);
        Assert.Equal(JsonValueKind.Null, order.GetProperty("marginTry").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await warehouse.GetAsync("/api/employees/pay")).StatusCode);
        Assert.Equal(11, (await Get(await server.SignIn("finance"), "/employees/pay")).GetArrayLength());
    }

    [Fact]
    public async Task The_dashboard_shows_each_role_its_own_work_and_no_costs()
    {
        async Task<JsonElement> For(string role) => await Get(await server.SignIn(role), "/dashboard");
        static HashSet<string> Kinds(JsonElement d) => d.GetProperty("attention").EnumerateArray().Select(a => a.GetProperty("kind").GetString()!).ToHashSet();
        var admin = await For("admin");
        var plan = (await Get(await server.SignIn("admin"), "/plan")).GetProperty("plan");
        var orders = plan.GetProperty("orders").EnumerateArray().ToList();
        Assert.Equal(orders.Count, admin.GetProperty("openOrders").GetInt32());
        Assert.Equal(orders.Count(o => o.GetProperty("daysLate").GetInt32() <= 0), admin.GetProperty("ordersOnTime").GetInt32());
        // Each row that is not about late orders appears only for a role that can act on it.
        var allowed = new Dictionary<string, string[]>
        {
            ["warehouse"] = ["orders_late", "shipments_late"],
            ["maintenance"] = ["orders_late", "maintenance_due"],
            ["quality"] = ["orders_late", "quality_waiting", "tickets_late", "tasks_due"],
            ["supplychain"] = ["orders_late", "shipments_late", "order_now"],
            ["sales"] = ["orders_late", "tickets_late", "tasks_due", "quotes_expiring"],
            ["finance"] = ["orders_late", "customers_overdue", "suppliers_overdue", "bills_to_book", "tickets_late", "tasks_due", "to_invoice"],
        };
        foreach (var (role, kinds) in allowed)
        {
            var seen = await For(role);
            Assert.Equal(Kinds(admin).Intersect(kinds).Order(), Kinds(seen).Order());
            Assert.DoesNotContain("Try\"", seen.GetRawText());
        }
        Assert.Contains("customers_overdue", Kinds(admin));
        int Count(string kind) => admin.GetProperty("attention").EnumerateArray().Where(a => a.GetProperty("kind").GetString() == kind).Sum(a => a.GetProperty("count").GetInt32());
        Assert.Equal(orders.Count(o => o.GetProperty("daysLate").GetInt32() > 0), Count("orders_late"));
        Assert.Equal(plan.GetProperty("purchases").EnumerateArray().Count(p => p.GetProperty("urgent").GetBoolean() || DateOnly.Parse(p.GetProperty("orderDate").GetString()!) <= ErpServer.Today), Count("order_now"));
        // The same despatches as on the invoices page, partly shipped orders included.
        Assert.Equal((await Get(await server.SignIn("admin"), "/edocuments")).GetProperty("toInvoice").EnumerateArray().Count(x => x.GetProperty("cancellationId").ValueKind == JsonValueKind.Null), Count("to_invoice"));
    }

    [Fact]
    public async Task Two_week_delay_is_previewed_then_saved_with_its_history()
    {
        var supply = await server.SignIn("supplychain");
        var admin = await server.SignIn("admin");
        var shipment = (await Get(admin, "/purchases")).EnumerateArray().SelectMany(p => p.GetProperty("lines").EnumerateArray())
            .SelectMany(l => l.GetProperty("shipments").EnumerateArray()).Single(s => s.GetProperty("reference").GetString() == "PO-1001/1");
        var id = shipment.GetProperty("id").GetInt32();
        var oldEta = DateOnly.Parse(shipment.GetProperty("eta").GetString()!);
        var newEta = oldEta.AddDays(14);

        var impact = await (await admin.PostAsJsonAsync("/api/plan/simulate", new { shipmentId = id, newEta, extraCostTry = 0, exchangeRateChangePct = 0 })).Content.ReadFromJsonAsync<JsonElement>();
        var late = impact.GetProperty("orders").EnumerateArray().Select(o => o.GetProperty("after")).First(o => o.GetProperty("daysLate").GetInt32() > 0);
        Assert.Equal("PO-1001/1", late.GetProperty("cause").GetProperty("reference").GetString());
        Assert.True(impact.GetProperty("marginAfter").GetDecimal() < impact.GetProperty("marginBefore").GetDecimal());

        var number = late.GetProperty("number").GetString();
        JsonElement Order(JsonElement plan) => plan.GetProperty("plan").GetProperty("orders").EnumerateArray().Single(o => o.GetProperty("number").GetString() == number);
        Assert.Equal(0, Order(await Get(admin, "/plan")).GetProperty("daysLate").GetInt32()); // a preview saves nothing

        (await supply.PostAsJsonAsync($"/api/shipments/{id}/eta", new { newEta, reason = "Port delay", extraCostTry = 0 })).EnsureSuccessStatusCode();
        Assert.Equal(late.GetProperty("expectedDate").GetString(), Order(await Get(admin, "/plan")).GetProperty("expectedDate").GetString());
        using var scope = server.Services.CreateScope();
        var change = await scope.ServiceProvider.GetRequiredService<ErpDb>().Set<EtaChange>().SingleAsync(c => c.ShipmentId == id);
        Assert.Equal((oldEta, newEta, "Port delay", "Demo Tedarik"), (change.OldEta, change.NewEta, change.Reason, change.ChangedBy));
        (await supply.PostAsJsonAsync($"/api/shipments/{id}/eta", new { newEta = oldEta, reason = "Back on schedule", extraCostTry = 0 })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Finished_job_moves_stock_and_costs_the_hours_worked()
    {
        var production = await server.SignIn("production");
        var finance = await server.SignIn("finance");
        var (wheel, rim) = (await ItemId(production, "WHEEL-R"), await ItemId(production, "RIM-28"));
        async Task<decimal> Stock(int id) => (await Get(production, "/items")).EnumerateArray().Single(i => i.GetProperty("id").GetInt32() == id).GetProperty("onHand").GetDecimal();
        var (wheels, rims) = (await Stock(wheel), await Stock(rim));
        var meta = await Get(production, "/meta");
        var center = meta.GetProperty("workCenters").EnumerateArray().Single(w => w.GetProperty("code").GetString() == "WC-WHEEL").GetProperty("id").GetInt32();
        var worker = meta.GetProperty("employees").EnumerateArray().Single(w => w.GetProperty("code").GetString() == "E-01").GetProperty("id").GetInt32();

        var job = (await (await production.PostAsJsonAsync("/api/jobs", new { itemId = wheel, quantity = 5, start = ErpServer.Today, madeFor = "SO-1001" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        (await production.PostAsJsonAsync($"/api/jobs/{job}/times", new { employeeId = worker, workCenterId = center, date = ErpServer.Today, hours = 4.5m, overtime = false })).EnsureSuccessStatusCode();
        (await production.PostAsJsonAsync($"/api/jobs/{job}/complete", new { quantity = 5 })).EnsureSuccessStatusCode();

        Assert.Equal((wheels + 5, rims - 6), (await Stock(wheel), await Stock(rim))); // 5 rims + 1% scrap, whole pieces
        var cost = (await Get(finance, $"/jobs/{job}/cost")).GetProperty("actual");
        Assert.Equal(1800, cost.GetProperty("labour").GetDecimal()); // 4.5 h x 72,000 / 180
        Assert.True(cost.GetProperty("material").GetDecimal() > 0);
        Assert.Equal("job_completed", await Problem(await production.PostAsJsonAsync($"/api/jobs/{job}/complete", new { quantity = 5 })));
    }

    [Fact]
    public async Task Part_receipt_adds_stock_and_leaves_the_rest_open()
    {
        var supply = await server.SignIn("supplychain");
        var steel = await ItemId(supply, "STEEL-32");
        var supplier = (await Get(supply, "/meta")).GetProperty("suppliers").EnumerateArray().Single(s => s.GetProperty("code").GetString() == "S-BUR");
        var body = new { supplierId = supplier.GetProperty("id").GetInt32(), routeId = supplier.GetProperty("routes")[0].GetProperty("id").GetInt32(), lines = new[] { new { itemId = steel, quantity = 130, @for = new[] { new { orderNumber = "SO-1002", quantity = 100 }, new { orderNumber = (string)null!, quantity = 30 } } } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("production")).PostAsJsonAsync("/api/purchases", body)).StatusCode);
        var id = (await (await supply.PostAsJsonAsync("/api/purchases", body)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        async Task<JsonElement> Line() => (await Get(supply, "/purchases")).EnumerateArray().Single(p => p.GetProperty("id").GetInt32() == id).GetProperty("lines")[0];
        Assert.Equal(250, (await Line()).GetProperty("quantity").GetDecimal()); // sold in lots of 125

        var shipment = (await Line()).GetProperty("shipments")[0].GetProperty("id").GetInt32();
        (await supply.PostAsJsonAsync($"/api/shipments/{shipment}/receive", new { quantity = 100 })).EnsureSuccessStatusCode();
        Assert.Equal("receipt_quantity", await Problem(await supply.PostAsJsonAsync($"/api/shipments/{shipment}/receive", new { quantity = 151 })));
        Assert.Equal(JsonValueKind.Null, (await Line()).GetProperty("shipments")[0].GetProperty("arrivedOn").ValueKind);
    }

    [Fact]
    public async Task Bom_refuses_loops_and_keeps_the_old_version_of_a_changed_line()
    {
        var planning = await server.SignIn("planning");
        var (bike, wheel, tube) = (await ItemId(planning, "BIKE-CITY"), await ItemId(planning, "WHEEL-F"), await ItemId(planning, "TUBE-28"));
        Assert.Equal("bom_loop", await Problem(await planning.PostAsJsonAsync("/api/bom-lines", new { parentId = wheel, componentId = bike, quantity = 1, scrapPct = 0 })));

        async Task<JsonElement> Line() => (await Get(planning, $"/items/{wheel}/bom")).GetProperty("tree").GetProperty("components").EnumerateArray().Single(c => c.GetProperty("itemId").GetInt32() == tube);
        var id = (await Line()).GetProperty("bomLineId").GetInt32();
        (await planning.PutAsJsonAsync($"/api/bom-lines/{id}", new { quantity = 1, scrapPct = 3 })).EnsureSuccessStatusCode();
        Assert.Equal(3, (await Line()).GetProperty("scrapPct").GetDecimal());
        var versions = (await Get(planning, $"/items/{wheel}/bom-versions")).EnumerateArray().ToList();
        Assert.Equal((ErpServer.Today.ToString("yyyy-MM-dd"), ErpServer.Today.AddDays(-1).ToString("yyyy-MM-dd")), (versions[0].GetProperty("validFrom").GetString(), versions[1].GetProperty("lastDay").GetString()));
        Assert.Equal(3, versions[0].GetProperty("changes").EnumerateArray().Single().GetProperty("newScrap").GetDecimal());
        using var scope = server.Services.CreateScope();
        Assert.Equal(0, (await scope.ServiceProvider.GetRequiredService<ErpDb>().BomLines.SingleAsync(b => b.Id == id)).ScrapPct);
    }

    [Fact]
    public async Task Stock_history_cannot_be_changed_even_in_the_database()
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
        await Assert.ThrowsAsync<PostgresException>(() => db.StockMovements.ExecuteUpdateAsync(m => m.SetProperty(x => x.Quantity, 1)));
        await Assert.ThrowsAsync<PostgresException>(() => db.StockMovements.ExecuteDeleteAsync());
    }

    [Theory]
    [InlineData("pdf", "%PDF")]
    [InlineData("docx", "PK")]
    public async Task Purchase_order_and_job_card_can_be_downloaded(string format, string signature)
    {
        var admin = await server.SignIn("admin");
        var purchase = (await Get(admin, "/purchases")).EnumerateArray().Last().GetProperty("id").GetInt32();
        await admin.PostAsJsonAsync("/api/jobs", new { itemId = await ItemId(admin, "FRAME-W"), quantity = 2, start = ErpServer.Today, madeFor = "" });
        var job = (await Get(admin, "/jobs"))[0].GetProperty("id").GetInt32();
        foreach (var path in (string[])[$"/api/purchases/{purchase}/document.{format}?lang=en", $"/api/jobs/{job}/document.{format}?lang=tr"])
            Assert.StartsWith(signature, System.Text.Encoding.Latin1.GetString(await admin.GetByteArrayAsync(path)));
    }

    [Fact]
    public async Task Picture_must_really_be_a_picture()
    {
        var planning = await server.SignIn("planning");
        var url = $"/api/items/{await ItemId(planning, "SPOKE")}/picture";
        Assert.Equal("picture_type", await Problem(await planning.PutAsync(url, new StringContent("<svg onload=alert(1)>"))));
        (await planning.PutAsync(url, new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))).EnsureSuccessStatusCode();
        Assert.Equal("image/png", (await planning.GetAsync(url)).Content.Headers.ContentType!.MediaType);
    }

    private static async Task<JsonElement> Post(HttpClient c, string path, object body)
    {
        var r = await c.PostAsJsonAsync("/api" + path, body);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, text);
        return text == "" ? default : JsonDocument.Parse(text).RootElement;
    }

    private static int Id(JsonElement e) => e.GetProperty("id").GetInt32();
    private static JsonElement Find(JsonElement list, string field, string value) => list.EnumerateArray().Single(x => x.GetProperty(field).GetString() == value);
    private static async Task<decimal> OnHand(HttpClient c, string code) => Find(await Get(c, "/items"), "code", code).GetProperty("onHand").GetDecimal();

    private static async Task<int> NewOrder(HttpClient admin, string customer, string item, decimal quantity, decimal price, string currency = "TRY") =>
        Id(await Post(admin, "/orders", new
        {
            customerId = Id(Find(await Get(admin, "/customers"), "name", customer)), itemId = await ItemId(admin, item), quantity, unitPrice = price, currency, requestedDate = ErpServer.Today.AddDays(200), deliveryDays = 1,
            penaltyPctPerDay = 0, penaltyCapPct = 0, terms = "EXW", originCharges = 0, freight = 0, insurance = 0, importDutyPct = 0, importFees = 0,
        }));

    private static readonly object Truck = new { leavesAt = "2027-01-04T15:00:00", carrierName = "", carrierTaxNumber = "", driverFirstName = "Deneme", driverLastName = "Sürücü", driverId = "10000000146", plate = "16 abc 123" };
    private static readonly object NoExtras = new { exchangeRate = 1, dueDate = ErpServer.Today.AddDays(30), mode = "Road", note = "" };

    [Fact]
    public async Task A_new_paint_line_with_shifts_adds_capacity_and_the_last_line_cannot_be_closed()
    {
        var planning = await server.SignIn("planning");
        var meta = await Get(planning, "/meta");
        var center = Find(meta.GetProperty("workCenters"), "code", "WC-PAINT");
        int Shift(string name) => Id(Find(meta.GetProperty("shifts"), "nameEn", name));
        object Line(string code, bool active, params int[] shifts) => new { code, name = code, nameEn = "", workCenterId = Id(center), stations = 1, shiftIds = shifts, active };
        var overlap = await planning.PostAsJsonAsync("/api/lines", Line("PAINT-9", true, Shift("Day"), Shift("Short day")));
        Assert.Equal("shifts_overlap", await Problem(overlap));
        await Post(planning, "/lines", Line("PAINT-2", true, Shift("Day"), Shift("Evening"), Shift("Night")));
        var line = Find(Find((await Get(planning, "/meta")).GetProperty("workCenters"), "code", "WC-PAINT").GetProperty("lines"), "code", "PAINT-2");
        Assert.Equal(22.5m, line.GetProperty("hoursPerDay").GetDecimal()); // 8 + 7.5 + 7
        (await planning.PutAsJsonAsync($"/api/lines/{Id(line)}/days", new { date = ErpServer.Today.AddDays(1), hours = 0, note = "Maintenance" })).EnsureSuccessStatusCode();
        var load = (await Get(planning, "/plan")).GetProperty("plan").GetProperty("capacity").EnumerateArray().Single(c => c.GetProperty("lineId").GetInt32() == Id(line));
        Assert.False(load.GetProperty("days")[1].GetProperty("working").GetBoolean());

        (await planning.PutAsJsonAsync($"/api/lines/{Id(line)}", Line("PAINT-2", false, Shift("Day")))).EnsureSuccessStatusCode();
        var first = Id(center.GetProperty("lines")[0]);
        Assert.Equal("center_needs_line", await Problem(await planning.PutAsJsonAsync($"/api/lines/{first}", Line("PAINT-1", false, Shift("Day")))));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("sales")).PostAsJsonAsync("/api/lines", Line("X", true, Shift("Day")))).StatusCode);
    }

    [Fact]
    public async Task A_job_is_handed_from_one_facility_to_the_next()
    {
        var admin = await server.SignIn("admin");
        var frame = await ItemId(admin, "FRAME-P");
        await Post(admin, $"/items/{await ItemId(admin, "FRAME-W")}/count", new { counted = 50, reason = "Test" });
        var job = Id(await Post(admin, "/jobs", new { itemId = frame, quantity = 10, start = ErpServer.Today, madeFor = "" }));
        async Task<JsonElement> Job() => (await Get(admin, "/jobs")).EnumerateArray().Single(j => Id(j) == job);
        var steps = (await Job()).GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(2, steps.Count);
        Assert.Equal(JsonValueKind.Null, steps[0].GetProperty("lineId").ValueKind); // subcontractor
        Assert.Equal(JsonValueKind.Number, steps[1].GetProperty("lineId").ValueKind);
        string Finish(JsonElement s) => $"/jobs/{job}/steps/{Id(s)}/finish";
        Assert.Equal("step_order", await Problem(await admin.PostAsJsonAsync("/api" + Finish(steps[1]), new { quantity = 10 })));

        var (raw, painted) = (await OnHand(admin, "FRAME-W"), await OnHand(admin, "FRAME-P"));
        await Post(admin, Finish(steps[0]), new { quantity = 9 });
        Assert.Equal((raw - 10, painted), (await OnHand(admin, "FRAME-W"), await OnHand(admin, "FRAME-P")));
        Assert.Equal("job_started", await Problem(await admin.PostAsync($"/api/jobs/{job}/cancel", null)));
        Assert.Equal("job_invalid", await Problem(await admin.PostAsJsonAsync("/api" + Finish(steps[1]), new { quantity = 10 }))); // only 9 were handed over
        await Post(admin, Finish(steps[1]), new { quantity = 8 });
        Assert.Equal(painted + 8, await OnHand(admin, "FRAME-P"));
        Assert.Equal("Completed", (await Job()).GetProperty("status").GetString());
        Assert.Equal(1100, (await Get(admin, $"/jobs/{job}/cost")).GetProperty("actual").GetProperty("subcontract").GetDecimal()); // 10 pieces x 110
    }

    [Fact]
    public async Task Night_shift_hours_cost_more_and_a_wrong_entry_can_be_taken_back()
    {
        var admin = await server.SignIn("admin");
        var meta = await Get(admin, "/meta");
        var job = Id(await Post(admin, "/jobs", new { itemId = await ItemId(admin, "FRAME-W"), quantity = 1, start = ErpServer.Today, madeFor = "" }));
        object Time(decimal hours) => new
        {
            employeeId = Id(Find(meta.GetProperty("employees"), "code", "E-01")), workCenterId = Id(Find(meta.GetProperty("workCenters"), "code", "WC-WELD")), date = ErpServer.Today, hours, overtime = false,
            shiftId = Id(Find(meta.GetProperty("shifts"), "nameEn", "Night")),
        };
        await Post(admin, $"/jobs/{job}/times", Time(7));
        await Post(admin, $"/jobs/{job}/times", Time(-2));
        Assert.Equal("time_correction", await Problem(await admin.PostAsJsonAsync($"/api/jobs/{job}/times", Time(-6))));
        Assert.Equal(2400, (await Get(admin, $"/jobs/{job}/cost")).GetProperty("actual").GetProperty("labour").GetDecimal()); // 5 h x 400 + 20%
        await admin.PostAsync($"/api/jobs/{job}/cancel", null);
    }

    [Fact]
    public async Task An_accepted_quote_becomes_orders_and_an_expired_one_does_not()
    {
        var sales = await server.SignIn("sales");
        var bike = await ItemId(sales, "BIKE-CITY");
        var customer = Id((await Get(sales, "/customers"))[0]);
        object Quote(decimal price) => new
        {
            customerId = customer, validUntil = ErpServer.Today.AddDays(10), currency = "TRY", deliveryDate = ErpServer.Today.AddDays(220), deliveryDays = 2, terms = "CIF", originCharges = 100, freight = 900, insurance = 0,
            importDutyPct = 0, importFees = 0, note = "", lines = new[] { new { itemId = bike, quantity = 10, unitPrice = price }, new { itemId = bike, quantity = 30, unitPrice = price } },
        };
        var help = await Post(sales, "/quotes/price", new { quote = Quote(1), targetMarginPct = 25 });
        var suggested = help.GetProperty("lines")[0].GetProperty("suggestedPrice").GetDecimal();
        var priced = await Post(sales, "/quotes/price", new { quote = Quote(suggested), targetMarginPct = 25 });
        Assert.InRange(priced.GetProperty("lines")[0].GetProperty("marginPct").GetDecimal(), 25, 25.01m);

        var id = Id(await Post(sales, "/quotes", Quote(suggested)));
        var orders = (await Post(sales, $"/quotes/{id}/accept", new { })).GetProperty("orders").EnumerateArray().Select(o => o.GetString()).ToList();
        Assert.Equal(2, orders.Count);
        var list = await Get(sales, "/orders");
        Assert.Equal((225, 675), (Find(list, "number", orders[0]!).GetProperty("freight").GetDecimal(), Find(list, "number", orders[1]!).GetProperty("freight").GetDecimal())); // 900 split by value
        Assert.Equal("quote_accepted", await Problem(await sales.PostAsJsonAsync($"/api/quotes/{id}/accept", new { })));
        Assert.StartsWith("%PDF", System.Text.Encoding.Latin1.GetString(await sales.GetByteArrayAsync($"/api/quotes/{id}/document.pdf?lang=tr")));

        var old = Id(await Post(sales, "/quotes", Quote(100)));
        using (var scope = server.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ErpDb>().Quotes.Where(q => q.Id == old).ExecuteUpdateAsync(q => q.SetProperty(x => x.ValidUntil, ErpServer.Today.AddDays(-1)));
        Assert.Equal("quote_expired", await Problem(await sales.PostAsJsonAsync($"/api/quotes/{old}/accept", new { })));
        foreach (var number in orders) await Post(sales, $"/orders/{Id(Find(list, "number", number!))}/cancel", new { quantity = Find(list, "number", number!).GetProperty("quantity").GetDecimal(), reason = "Test", stopJobs = Array.Empty<int>(), charges = Array.Empty<object>() });
    }

    [Fact]
    public async Task A_cost_simulation_starts_at_the_cost_of_the_quote_and_saves_nothing()
    {
        var planning = await server.SignIn("planning");
        var sales = await server.SignIn("sales");
        var (bike, drive) = (await ItemId(sales, "BIKE-CITY"), await ItemId(sales, "DRIVE-7"));
        object Simulation(object rates, object[] parts, int quantity = 60) => new
        {
            currency = "EUR", terms = "DAP", originCharges = 250, freight = 1400, insurance = 60, importDutyPct = 0, importFees = 0, lines = new[] { new { itemId = bike, quantity, unitPrice = 285 } }, targetMarginPct = 25,
            rates, parts, materialPct = 0, freightPct = 0, labourPct = 0, subcontractPct = 0,
        };
        static decimal Of(JsonElement e, string side, string name) => e.GetProperty(side).GetProperty(name).GetDecimal();
        static JsonElement Part(JsonElement e, int id) => e.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("itemId").GetInt32() == id);

        var same = await Post(sales, "/cost-simulation", Simulation(new { }, []));
        Assert.Equal(same.GetProperty("today").GetRawText(), same.GetProperty("simulated").GetRawText());
        var quote = await Post(sales, "/quotes/price", new
        {
            quote = new { customerId = 1, validUntil = ErpServer.Today, currency = "EUR", deliveryDate = ErpServer.Today.AddDays(90), deliveryDays = 8, terms = "DAP", originCharges = 250, freight = 1400, insurance = 60, importDutyPct = 0, importFees = 0, note = "",
                lines = new[] { new { itemId = bike, quantity = 60, unitPrice = 285 } } }, targetMarginPct = 25,
        });
        Assert.Equal(quote.GetProperty("lines")[0].GetProperty("marginPct").GetDecimal(), Of(same, "today", "marginPct"));

        // The parts and the rest of the cost add up, and only the USD parts move with the dollar.
        var dollar = await Post(sales, "/cost-simulation", Simulation(new Dictionary<string, decimal> { ["USD"] = 54 }, []));
        var moved = dollar.GetProperty("parts").EnumerateArray().Sum(p => p.GetProperty("costAfter").GetDecimal() - p.GetProperty("costBefore").GetDecimal());
        Assert.InRange(Of(dollar, "today", "profitTry") - Of(dollar, "simulated", "profitTry") - moved, -0.01m, 0.01m);
        Assert.True(moved > 0);
        var saddle = Part(dollar, await ItemId(sales, "SADDLE"));
        Assert.Equal(saddle.GetProperty("costBefore").GetDecimal(), saddle.GetProperty("costAfter").GetDecimal());

        // Another supplier. Sales sees who and how long, but not the price list.
        var german = Part(same, drive).GetProperty("options").EnumerateArray().Single(o => !o.GetProperty("inPlan").GetBoolean() && o.GetProperty("mode").GetString() == "Road");
        Assert.Equal(JsonValueKind.Null, german.GetProperty("listPrice").ValueKind);
        object chosen = new { itemId = drive, supplierPartId = german.GetProperty("supplierPartId").GetInt32(), routeId = german.GetProperty("routeId").GetInt32() };
        var switched = await Post(planning, "/cost-simulation", Simulation(new { }, [chosen]));
        Assert.Equal(44, Part(switched, drive).GetProperty("options").EnumerateArray().Single(o => o.GetProperty("supplierPartId").GetInt32() == german.GetProperty("supplierPartId").GetInt32()).GetProperty("listPrice").GetProperty("price").GetDecimal());
        Assert.NotEqual(Part(switched, drive).GetProperty("costBefore").GetDecimal(), Part(switched, drive).GetProperty("costAfter").GetDecimal());
        Assert.Equal(same.GetRawText(), (await Post(sales, "/cost-simulation", Simulation(new { }, []))).GetRawText());

        Assert.Equal("route_invalid", await Problem(await sales.PostAsJsonAsync("/api/cost-simulation", Simulation(new { }, [new { itemId = drive, supplierPartId = 9999, routeId = 1 }]))));
        Assert.Equal("simulation_invalid", await Problem(await sales.PostAsJsonAsync("/api/cost-simulation", Simulation(new Dictionary<string, decimal> { ["USD"] = 0 }, []))));
        Assert.Equal("currency_unknown", await Problem(await sales.PostAsJsonAsync("/api/cost-simulation", Simulation(new Dictionary<string, decimal> { ["XYZ"] = 5 }, []))));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).PostAsJsonAsync("/api/cost-simulation", Simulation(new { }, []))).StatusCode);
    }

    [Fact]
    public async Task Cancelling_part_of_an_order_charges_the_parts_bought_for_it()
    {
        var admin = await server.SignIn("admin");
        var finance = await server.SignIn("finance");
        var id = await NewOrder(admin, "Örnek Lojistik", "BIKE-CARGO", 10, 20000);
        var number = (await Get(admin, "/orders")).EnumerateArray().Single(o => Id(o) == id).GetProperty("number").GetString();
        var bursa = Find((await Get(admin, "/meta")).GetProperty("suppliers"), "code", "S-BUR");
        await Post(admin, "/purchases", new { supplierId = Id(bursa), routeId = Id(bursa.GetProperty("routes")[0]), lines = new[] { new { itemId = await ItemId(admin, "CARGO-BOX"), quantity = 10, @for = new[] { new { orderNumber = number, quantity = 10 } } } } });
        var job = Id(await Post(admin, "/jobs", new { itemId = await ItemId(admin, "BIKE-CARGO"), quantity = 10, start = ErpServer.Today, madeFor = number }));

        var preview = await Get(admin, $"/orders/{id}/cancellation?quantity=4");
        var part = preview.GetProperty("parts")[0];
        Assert.Equal((4, 3200), (part.GetProperty("quantity").GetDecimal(), part.GetProperty("unitPrice").GetDecimal())); // 4 of the 10 boxes
        Assert.Equal(job, Id(preview.GetProperty("jobs")[0]));
        await Post(admin, $"/orders/{id}/cancel", new { quantity = 4, reason = "Customer changed plans", stopJobs = new[] { job }, charges = new[] { new { code = "CARGO-BOX", name = "Kargo kasası", quantity = 4, unit = "adet", unitPrice = 3200, vatPct = 20 } } });
        var order = (await Get(admin, "/orders")).EnumerateArray().Single(o => Id(o) == id);
        Assert.Equal(6, order.GetProperty("quantity").GetDecimal());
        Assert.Equal("Cancelled", (await Get(admin, "/jobs")).EnumerateArray().Single(j => Id(j) == job).GetProperty("status").GetString());

        var cancellation = Id(order.GetProperty("cancellations")[0]);
        var invoice = Id(await Post(finance, $"/cancellations/{cancellation}/invoice", NoExtras));
        var row = (await Get(finance, "/edocuments")).GetProperty("invoices").EnumerateArray().Single(i => Id(i) == invoice);
        Assert.Equal((12800, 2560, 15360, "EInvoice"), (row.GetProperty("net").GetDecimal(), row.GetProperty("vat").GetDecimal(), row.GetProperty("total").GetDecimal(), row.GetProperty("kind").GetString()));
        Assert.Equal("already_invoiced", await Problem(await finance.PostAsJsonAsync($"/api/cancellations/{cancellation}/invoice", NoExtras)));

        await Post(admin, $"/orders/{id}/cancel", new { quantity = 6, reason = "The rest too", stopJobs = Array.Empty<int>(), charges = Array.Empty<object>() });
        Assert.DoesNotContain((await Get(admin, "/plan")).GetProperty("plan").GetProperty("orders").EnumerateArray(), o => o.GetProperty("orderId").GetInt32() == id);
    }

    [Fact]
    public async Task Delivery_writes_the_despatch_and_the_invoice_is_sent_once_an_integrator_is_connected()
    {
        var admin = await server.SignIn("admin");
        var id = await NewOrder(admin, "Örnek Belediye", "BIKE-CITY", 2, 1000.55m);
        await Post(admin, $"/items/{await ItemId(admin, "BIKE-CITY")}/count", new { counted = 10, reason = "Test" });
        Assert.Equal("order_not_delivered", await Problem(await admin.PostAsJsonAsync($"/api/orders/{id}/invoice", NoExtras)));
        var despatch = await Post(admin, $"/orders/{id}/deliver", Truck);
        Assert.Matches("^IRS2027[0-9]{9}$", despatch.GetProperty("number").GetString());
        Assert.Equal(8, await OnHand(admin, "BIKE-CITY"));

        // Taken back before sending: stock returns, the number stays used, and the next one follows without a gap.
        await Post(admin, $"/despatches/{Id(despatch)}/cancel", new { });
        Assert.Equal(10, await OnHand(admin, "BIKE-CITY"));
        var second = await Post(admin, $"/orders/{id}/deliver", Truck);
        static long Serial(JsonElement e) => long.Parse(e.GetProperty("number").GetString()![7..]);
        Assert.Equal(Serial(despatch) + 1, Serial(second));

        var invoice = await Post(admin, $"/orders/{id}/invoice", NoExtras);
        Assert.Equal("already_invoiced", await Problem(await admin.PostAsJsonAsync($"/api/despatches/{Id(second)}/cancel", new { })));
        var xml = await admin.GetStringAsync($"/api/invoices/{Id(invoice)}/xml");
        Assert.Contains("<cbc:PayableAmount currencyID=\"TRY\">2401.32</cbc:PayableAmount>", xml);
        Assert.Contains(second.GetProperty("number").GetString()!, xml);

        async Task<string?> Status() => (await Get(admin, "/edocuments")).GetProperty("invoices").EnumerateArray().Single(i => Id(i) == Id(invoice)).GetProperty("status").GetString();
        var send = $"/api/invoices/{Id(invoice)}/send";
        Assert.Equal("edoc_not_connected", await Problem(await admin.PostAsJsonAsync(send, new { })));
        Assert.Equal("Ready", await Status());
        server.Gateway.Connected = true;
        server.Gateway.Answer = _ => throw new HttpRequestException("line dropped");
        Assert.Equal(HttpStatusCode.InternalServerError, (await admin.PostAsJsonAsync(send, new { })).StatusCode);
        Assert.Equal("Sending", await Status()); // perhaps it arrived, so it can be sent again but not cancelled
        Assert.Equal("edoc_status", await Problem(await admin.PostAsJsonAsync($"/api/invoices/{Id(invoice)}/cancel", new { })));
        server.Gateway.Answer = _ => new(EDocumentStatus.Sent, "");
        (await admin.PostAsJsonAsync(send, new { })).EnsureSuccessStatusCode();
        Assert.Single(server.Gateway.Sent.Distinct()); // the same ETTN both times
        await Post(admin, $"/invoices/{Id(invoice)}/refresh", new { });
        Assert.Equal("Accepted", await Status());
        server.Gateway.Connected = false;

        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
        await Assert.ThrowsAsync<PostgresException>(() => db.Invoices.ExecuteUpdateAsync(i => i.SetProperty(x => x.Xml, "")));
        await Assert.ThrowsAsync<PostgresException>(() => db.Despatches.ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Part_payments_advances_and_other_currencies_give_the_right_balance()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("sales")).GetAsync("/api/money")).StatusCode);
        var finance = await server.SignIn("finance");
        var admin = await server.SignIn("admin");
        var customer = Id(await Post(admin, "/customers", new { name = "Para Testi", taxNumber = "", taxOffice = "", street = "", district = "", city = "", postalCode = "", country = "Germany", countryCode = "DE", email = "", eInvoiceUser = false, eInvoiceAlias = "", eDespatchAlias = "", active = true }));
        object Bill(string number, string currency, decimal net) => new { number, customerId = customer, date = "2026-12-01", dueDate = "2026-12-20", currency, net, vat = 0, note = "" };
        object Pay(decimal amount, string currency, params object[] uses) => new { incoming = true, customerId = customer, date = "2027-01-04", amount, currency, method = "Transfer", reference = "", note = "", uses };
        async Task<JsonElement> Money() => await Get(finance, "/money");
        async Task<(decimal Balance, decimal Overdue, decimal Advance)> Account(string currency)
        {
            var a = (await Money()).GetProperty("accounts").EnumerateArray().SingleOrDefault(x => x.GetProperty("customerId").ValueKind == JsonValueKind.Number && x.GetProperty("customerId").GetInt32() == customer && x.GetProperty("currency").GetString() == currency);
            return a.ValueKind == JsonValueKind.Undefined ? default : (a.GetProperty("balance").GetDecimal(), a.GetProperty("overdue").GetDecimal(), a.GetProperty("advance").GetDecimal());
        }

        var euro = Id(await Post(finance, "/money/bills", Bill("A-1", "EUR", 1000)));
        await Post(finance, "/money/payments", Pay(400, "EUR", new { kind = "Bill", id = euro, amount = 400, taken = 400 }));
        Assert.Equal((600, 600, 0), await Account("EUR"));
        Assert.Equal("use_too_much", await Problem(await finance.PostAsJsonAsync("/api/money/payments", Pay(700, "EUR", new { kind = "Bill", id = euro, amount = 700, taken = 700 }))));
        Assert.Equal("payment_short", await Problem(await finance.PostAsJsonAsync("/api/money/payments", Pay(100, "EUR", new { kind = "Bill", id = euro, amount = 200, taken = 200 }))));
        Assert.Equal("use_invalid", await Problem(await finance.PostAsJsonAsync("/api/money/payments", Pay(100, "EUR", new { kind = "Bill", id = euro, amount = 100, taken = 50 }))));
        Assert.Equal("money_linked", await Problem(await finance.PostAsJsonAsync($"/api/money/bills/{euro}/cancel", new { })));

        // An advance in lira settles part of the euro bill at the rate both sides agreed.
        var advance = await Post(finance, "/money/payments", Pay(30000, "TRY"));
        Assert.Equal((-30000, 0, 30000), await Account("TRY"));
        await Post(finance, $"/money/payments/{Id(advance)}/uses", new[] { new { kind = "Bill", id = euro, amount = 500, taken = 26000 } });
        Assert.Equal((-4000, 0, 4000), await Account("TRY"));
        Assert.Equal((100, 100, 0), await Account("EUR"));

        // The cheque bounced: everything it settled is open again, and the entry stays visible.
        await Post(finance, $"/money/payments/{Id(advance)}/cancel", new { reason = "Karşılıksız" });
        Assert.Equal(default, await Account("TRY"));
        Assert.Equal((600, 600, 0), await Account("EUR"));
        Assert.Contains((await Money()).GetProperty("payments").EnumerateArray(), p => Id(p) == Id(advance) && p.GetProperty("cancelReason").GetString() == "Karşılıksız");

        // A refund brings the balance up, not down.
        await Post(finance, "/money/payments", Pay(700, "EUR", new { kind = "Bill", id = euro, amount = 600, taken = 600 }));
        Assert.Equal((-100, 0, 100), await Account("EUR"));
        await Post(finance, "/money/payments", new { incoming = false, customerId = customer, date = "2027-01-04", amount = 100, currency = "EUR", method = "Transfer", reference = "", note = "", uses = Array.Empty<object>() });
        Assert.Equal(0, (await Account("EUR")).Balance);
        Assert.Equal((byte)'%', (await finance.GetByteArrayAsync($"/api/money/statement/document.pdf?customerId={customer}"))[0]);

        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
        await Assert.ThrowsAsync<PostgresException>(() => db.Payments.ExecuteUpdateAsync(p => p.SetProperty(x => x.Amount, 1)));
    }

    [Fact]
    public async Task Goods_that_arrived_wait_for_the_suppliers_bill()
    {
        var admin = await server.SignIn("admin");
        var bill = (await Get(admin, "/purchases")).EnumerateArray().First(p => p.GetProperty("number").GetString() == "PO-1001");
        var shipment = bill.GetProperty("lines")[0].GetProperty("shipments")[0];
        async Task<decimal> Waiting() => (await Get(admin, "/money")).GetProperty("toBill").EnumerateArray().Where(x => x.GetProperty("number").GetString() == bill.GetProperty("number").GetString()).Sum(x => x.GetProperty("net").GetDecimal());
        var before = await Waiting();
        await Post(admin, $"/shipments/{Id(shipment)}/receive", new { quantity = 10 });
        var price = bill.GetProperty("lines")[0].GetProperty("unitPrice").GetDecimal();
        Assert.Equal(before + 10 * price, await Waiting());
        object Body() => new { number = "INV-55", supplierId = bill.GetProperty("supplierId").GetInt32(), purchaseOrderId = Id(bill), date = "2027-01-04", dueDate = "2027-02-04", currency = "USD", net = before + 10 * price, vat = 0, note = "" };
        await Post(admin, "/money/bills", Body());
        Assert.Equal(0, await Waiting());
        Assert.Equal("bill_exists", await Problem(await admin.PostAsJsonAsync("/api/money/bills", Body())));
    }

    [Fact]
    public async Task Goods_wait_for_the_check_and_can_be_traced_from_supplier_to_customer_and_back()
    {
        var admin = await server.SignIn("admin");
        var quality = await server.SignIn("quality");
        async Task<JsonElement> Inspection(string reference) => (await Get(admin, "/inspections")).EnumerateArray().Last(i => i.GetProperty("reference").GetString() == reference);
        object Result(JsonElement inspection, decimal size, decimal rejected, string note, object[] lots) => new
        {
            results = inspection.GetProperty("checks").EnumerateArray().Select(c => new { checkId = Id(c), measured = c.GetProperty("min").ValueKind == JsonValueKind.Null ? (decimal?)null : size, ok = true }),
            rejected, rejectedLots = lots, action = "ReturnToSupplier", note,
        };

        // A batch of hubs arrives: on hold, then 6 of 20 go back.
        var purchase = (await Get(admin, "/purchases")).EnumerateArray().Single(p => p.GetProperty("number").GetString() == "PO-1002");
        var shipment = purchase.GetProperty("lines")[0].GetProperty("shipments")[0];
        var reference = shipment.GetProperty("reference").GetString()!;
        var before = await OnHand(admin, "DRIVE-7");
        await Post(admin, $"/shipments/{Id(shipment)}/receive", new { quantity = 20, supplierLot = "BATCH-9" });
        Assert.Equal(before, await OnHand(admin, "DRIVE-7"));
        Assert.Equal(20, Find(await Get(admin, "/items"), "code", "DRIVE-7").GetProperty("onHold").GetDecimal());
        var check = await Inspection(reference);
        var lot = check.GetProperty("lots")[0].GetProperty("lotId").GetInt32();
        var finish = $"/api/inspections/{Id(check)}/finish";
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).PostAsJsonAsync(finish, Result(check, 0, 0, "", []))).StatusCode);
        Assert.Equal("check_missing", await Problem(await quality.PostAsJsonAsync(finish, new { results = Array.Empty<object>(), rejected = 0, rejectedLots = Array.Empty<object>(), action = "Scrap", note = "" })));
        Assert.Equal("reject_note", await Problem(await quality.PostAsJsonAsync(finish, Result(check, 0, 0, "", [new { lotId = lot, quantity = 6 }]))));
        (await quality.PostAsJsonAsync(finish, Result(check, 0, 0, "Diş kırık", [new { lotId = lot, quantity = 6 }]))).EnsureSuccessStatusCode();
        Assert.Equal(before + 14, await OnHand(admin, "DRIVE-7"));
        Assert.Equal("inspection_done", await Problem(await quality.PostAsJsonAsync(finish, Result(check, 0, 0, "x", []))));

        // Two bikes with their own serial numbers, made with a scanned part of that batch.
        foreach (var part in new[] { "FRAME-P", "WHEEL-F", "WHEEL-R", "BRAKE-SET", "SADDLE", "HANDLEBAR" })
            await Post(admin, $"/items/{await ItemId(admin, part)}/count", new { counted = 500, reason = "Test" });
        var bike = await ItemId(admin, "BIKE-CITY");
        var job = await Post(admin, "/jobs", new { itemId = bike, quantity = 2, start = ErpServer.Today, madeFor = "" });
        await Post(admin, $"/jobs/{Id(job)}/complete", new { quantity = 2, lots = new[] { lot } });
        var made = await Inspection(job.GetProperty("number").GetString()!);
        var serials = made.GetProperty("lots").EnumerateArray().Select(l => l.GetProperty("lotId").GetInt32()).ToArray();
        Assert.Equal(2, serials.Length);
        Assert.Equal("reject_note", await Problem(await quality.PostAsJsonAsync($"/api/inspections/{Id(made)}/finish", Result(made, 60, 0, "", [])))); // torque out of range
        (await quality.PostAsJsonAsync($"/api/inspections/{Id(made)}/finish", Result(made, 40, 0, "", []))).EnsureSuccessStatusCode();

        var order = await NewOrder(admin, "Örnek Belediye", "BIKE-CITY", 2, 1000);
        Assert.Equal("lot_unavailable", await Problem(await admin.PostAsJsonAsync($"/api/orders/{order}/deliver", Truck.With("lots", new[] { lot }))));
        await Post(admin, $"/orders/{order}/deliver", Truck.With("lots", serials));
        var number = (await Get(admin, "/orders")).EnumerateArray().Single(o => Id(o) == order).GetProperty("number").GetString();

        var bikeTrace = await Get(admin, $"/lots/{serials[0]}/trace");
        Assert.Contains(bikeTrace.GetProperty("madeFrom").EnumerateArray(), n => n.GetProperty("lotId").GetInt32() == lot && n.GetProperty("party").GetString() == "Sample Shanghai Parts");
        Assert.Equal(number, bikeTrace.GetProperty("wentInto")[0].GetProperty("number").GetString());
        var made2 = (await Get(admin, $"/lots/{lot}/trace")).GetProperty("wentInto")[0].GetProperty("next").EnumerateArray().ToList();
        Assert.Equal(2, made2.Count);
        Assert.Equal("Örnek Belediye", made2[0].GetProperty("next")[0].GetProperty("party").GetString());
        Assert.Equal("lot", (await Get(admin, "/scan?code=batch-9"))[0].GetProperty("kind").GetString());
        Assert.Equal((byte)'%', (await admin.GetByteArrayAsync($"/api/labels.pdf?lotId={lot}&copies=2"))[0]);

        // One bike comes back, is scrapped, and lowers what the customer owes.
        await Post(admin, $"/orders/{order}/invoice", NoExtras);
        Assert.Equal("return_lots", await Problem(await admin.PostAsJsonAsync("/api/returns", new { orderId = order, quantity = 1, lots = Array.Empty<object>(), reason = "Çatlak", customerDocument = "" })));
        var stockBefore = await OnHand(admin, "BIKE-CITY");

        // A complaint finds the order from the serial number, but only for the customer who received it.
        var serial = bikeTrace.GetProperty("lot").GetProperty("number").GetString()!;
        async Task<object> Complaint(string customer, string lotNumber) => new { customerId = Id(Find(await Get(admin, "/customers"), "name", customer)), kind = "Complaint", priority = "High", subject = "Çatlak", description = "", lotNumber };
        Assert.Equal("ticket_lot", await Problem(await admin.PostAsJsonAsync("/api/crm/tickets", await Complaint("Örnek Lojistik", serial))));
        Assert.Equal("lot_unknown", await Problem(await admin.PostAsJsonAsync("/api/crm/tickets", await Complaint("Örnek Belediye", "YOK-1"))));
        var complaint = await Post(quality, "/crm/tickets", await Complaint("Örnek Belediye", serial.ToLowerInvariant()));
        Assert.Equal(number, Find((await Get(quality, "/crm")).GetProperty("tickets"), "number", complaint.GetProperty("number").GetString()!).GetProperty("order").GetString());

        var back = await Post(admin, "/returns", new { orderId = order, quantity = 1, lots = new[] { new { lotId = serials[1], quantity = 1 } }, reason = "Çatlak", customerDocument = "IRS-1" });
        Assert.Equal("return_quantity", await Problem(await admin.PostAsJsonAsync("/api/returns", new { orderId = order, quantity = 2, lots = Array.Empty<object>(), reason = "x", customerDocument = "" })));
        var returned = await Inspection(back.GetProperty("number").GetString()!);
        Assert.Equal("reject_supplier", await Problem(await quality.PostAsJsonAsync($"/api/inspections/{Id(returned)}/finish", Result(returned, 40, 0, "x", [new { lotId = serials[1], quantity = 1 }]))));
        (await quality.PostAsJsonAsync($"/api/inspections/{Id(returned)}/finish", Result(returned, 40, 0, "", []))).EnsureSuccessStatusCode();
        Assert.Equal(stockBefore + 1, await OnHand(admin, "BIKE-CITY"));
        await Post(admin, $"/money/returns/{Id(back)}/credit", new { amount = 1200, date = ErpServer.Today, reference = "IADE-1" });
        Assert.Equal("already_credited", await Problem(await admin.PostAsJsonAsync($"/api/money/returns/{Id(back)}/credit", new { amount = 1200, date = ErpServer.Today, reference = "IADE-1" })));
        var invoice = (await Get(admin, "/money")).GetProperty("documents").EnumerateArray().Single(d => d.GetProperty("order").GetString() == number);
        Assert.Equal((2400, 1200), (invoice.GetProperty("total").GetDecimal(), invoice.GetProperty("open").GetDecimal()));
    }

    [Fact]
    public async Task Reports_count_what_was_delivered_and_hide_what_a_role_may_not_see()
    {
        var admin = await server.SignIn("admin");
        async Task<decimal> Month(string field) => (await Get(admin, "/reports?months=1")).GetProperty("months")[0].GetProperty(field).GetDecimal();
        var (sales, deliveries, onTime) = (await Month("salesTry"), await Month("deliveries"), await Month("onTime"));
        await Post(admin, $"/items/{await ItemId(admin, "WHEEL-F")}/count", new { counted = 900, reason = "Test" });
        await Post(admin, $"/orders/{await NewOrder(admin, "Örnek Belediye", "WHEEL-F", 10, 100)}/deliver", Truck);
        await Post(admin, $"/orders/{await NewOrder(admin, "Örnek Belediye", "WHEEL-F", 10, 2, "EUR")}/deliver", Truck);
        Assert.Equal((sales + 1000 + 20 * 52, deliveries + 2, onTime + 2), (await Month("salesTry"), await Month("deliveries"), await Month("onTime")));
        // The six months of sample history: Shanghai was late with two of three shipments.
        var suppliers = (await Get(admin, "/reports?months=7")).GetProperty("suppliers");
        var shanghai = Find(suppliers, "name", "Sample Shanghai Parts");
        Assert.True(shanghai.GetProperty("onTime").GetInt32() < shanghai.GetProperty("shipments").GetInt32());

        var seen = await Get(await server.SignIn("sales"), "/reports?months=6");
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("now").GetProperty("stockValueTry").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("now").GetProperty("customersOverdueTry").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).GetAsync("/api/reports?months=6")).StatusCode);
    }

    [Fact]
    public async Task A_customers_own_price_goes_first_and_other_currencies_are_converted()
    {
        var sales = await server.SignIn("sales");
        var (city, cargo) = (await ItemId(sales, "BIKE-CITY"), await ItemId(sales, "BIKE-CARGO"));
        var customers = await Get(sales, "/customers");
        var (german, shop) = (Id(Find(customers, "name", "Beispiel Radhaus GmbH")), Id(Find(customers, "name", "Örnek Bisiklet Mağazası")));
        async Task<(decimal Price, bool Own)?> Price(int item, int customer, int quantity, string currency) =>
            (await Get(sales, $"/sales-prices/find?itemId={item}&customerId={customer}&quantity={quantity}&currency={currency}")).GetProperty("found") is { ValueKind: JsonValueKind.Object } f ? (f.GetProperty("price").GetDecimal(), f.GetProperty("own").GetBoolean()) : null;

        Assert.Equal((290, false), await Price(city, german, 10, "EUR"));
        Assert.Equal((285, true), await Price(city, german, 50, "EUR"));
        Assert.Equal((290, false), await Price(city, shop, 50, "EUR"));
        Assert.Equal((285 * 52, true), await Price(city, german, 60, "TRY")); // the agreement holds in lira too
        Assert.Equal((Math.Round(440m * 52 / 45, 2), false), await Price(cargo, shop, 1, "USD") is { } usd ? (usd.Price, usd.Own) : default);
        Assert.Null(await Price(await ItemId(sales, "SADDLE"), shop, 1, "TRY"));

        await Post(sales, "/sales-prices", new { itemId = cargo, customerId = shop, minQuantity = 0, price = 470, currency = "USD", validFrom = ErpServer.Today, lastDay = ErpServer.Today.AddDays(30) });
        Assert.Equal((470, true), await Price(cargo, shop, 1, "USD"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("warehouse")).GetAsync("/api/sales-prices")).StatusCode);
    }

    [Fact]
    public async Task A_breakdown_closes_the_line_until_it_is_repaired_with_parts_from_stock()
    {
        var service = await server.SignIn("maintenance");
        var admin = await server.SignIn("admin");
        var state = await Get(service, "/maintenance");
        var booth = Find(state.GetProperty("machines"), "code", "MC-04");
        async Task<decimal> Open(DateOnly day) => (await Get(service, "/plan")).GetProperty("plan").GetProperty("capacity").EnumerateArray().Single(c => c.GetProperty("lineId").GetInt32() == booth.GetProperty("lineId").GetInt32())
            .GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == $"{day:yyyy-MM-dd}").GetProperty("availableHours").GetDecimal();
        Assert.Equal(8, await Open(ErpServer.Today));
        Assert.Equal(4, await Open(new DateOnly(2027, 1, 18))); // the filter change is due on Saturday the 16th, so it goes on Monday

        object Broken(decimal hours) => new { machineId = Id(booth), planId = (int?)null, breakdown = true, description = "Isıtıcı", date = ErpServer.Today, hours };
        // Standing still for ten weeks would make customers wait; the preview says so and saves nothing.
        var impact = await Post(service, "/maintenance/preview", new { machineId = Id(booth), date = ErpServer.Today, hours = 400 });
        Assert.NotEmpty(impact.GetProperty("orders").EnumerateArray());
        Assert.Equal(8, await Open(ErpServer.Today));

        var job = await Post(service, "/maintenance/jobs", Broken(10));
        Assert.Equal((0, 6), (await Open(ErpServer.Today), await Open(ErpServer.Today.AddDays(1))));
        var saddles = await OnHand(admin, "SADDLE");
        Assert.Equal("parts_short", await Problem(await service.PostAsJsonAsync($"/api/maintenance/jobs/{Id(job)}/finish", new { hours = 9, note = "", serviceCostTry = 100, parts = new[] { new { itemId = await ItemId(admin, "SADDLE"), quantity = 5000 } } })));
        await Post(service, $"/maintenance/jobs/{Id(job)}/finish", new { hours = 9, note = "", serviceCostTry = 100, parts = new[] { new { itemId = await ItemId(admin, "SADDLE"), quantity = 2 } } });
        Assert.Equal((saddles - 2, 8), (await OnHand(admin, "SADDLE"), await Open(ErpServer.Today)));
        Assert.Equal(100 + 2 * 340, Find((await Get(admin, "/maintenance")).GetProperty("jobs"), "number", job.GetProperty("number").GetString()!).GetProperty("costTry").GetDecimal());

        // Regular maintenance starts a new interval when it is done, and only one can be open.
        var filter = Find(state.GetProperty("plans"), "nameEn", "Filter change");
        var day = (await Get(service, $"/maintenance/plans/{Id(filter)}/best-day")).GetProperty("date").GetString();
        object Planned() => new { machineId = Id(booth), planId = Id(filter), breakdown = false, description = "Filtre", date = day, hours = 4 };
        var planned = await Post(service, "/maintenance/jobs", Planned());
        Assert.Equal("maintenance_open", await Problem(await service.PostAsJsonAsync("/api/maintenance/jobs", Planned())));
        await Post(service, $"/maintenance/jobs/{Id(planned)}/finish", new { hours = 4, note = "", serviceCostTry = 0, parts = Array.Empty<object>() });
        Assert.Equal($"{ErpServer.Today.AddDays(30):yyyy-MM-dd}", Find((await Get(service, "/maintenance")).GetProperty("plans"), "nameEn", "Filter change").GetProperty("nextDue").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("sales")).PostAsJsonAsync("/api/maintenance/jobs", Broken(1))).StatusCode);
    }

    [Fact]
    public async Task Customer_contacts_tasks_and_tickets_are_followed_until_done()
    {
        var sales = await server.SignIn("sales");
        var customer = Id(Find(await Get(sales, "/customers"), "name", "Örnek Belediye"));
        var me = Id(await Get(sales, "/me"));
        async Task<JsonElement> Card() => await Get(sales, $"/crm/customers/{customer}");

        var contact = await Post(sales, "/crm/contacts", new { customerId = customer, name = "Test Kişi", title = "", email = "kisi@example.com", phone = "555", note = "", active = true });
        // A call with a next step makes a task for a person who may see customers.
        object Call(int by) => new { customerId = customer, kind = "Call", contactId = Id(contact), date = ErpServer.Today, text = "Test görüşmesi", followUpText = "Test işi", followUpOn = ErpServer.Today.AddDays(3), followUpBy = by };
        var admin = await server.SignIn("admin");
        var warehouse = Id(Find((await Get(admin, "/users")).GetProperty("users"), "email", "warehouse@demo.local"));
        Assert.Equal("assignee_invalid", await Problem(await sales.PostAsJsonAsync("/api/crm/activities", Call(warehouse))));
        Assert.DoesNotContain((await Card()).GetProperty("activities").EnumerateArray(), a => a.GetProperty("text").GetString() == "Test görüşmesi");
        await Post(sales, "/crm/activities", Call(me));
        var task = Find((await Get(sales, "/crm")).GetProperty("tasks"), "text", "Test işi");
        await Post(sales, $"/crm/tasks/{Id(task)}/done", new { });
        Assert.Equal("task_done", await Problem(await sales.PostAsJsonAsync($"/api/crm/tasks/{Id(task)}/done", new { })));
        Assert.DoesNotContain((await Get(sales, "/crm")).GetProperty("tasks").EnumerateArray(), x => Id(x) == Id(task));

        // An order of somebody else cannot be linked.
        var orders = (await Get(sales, "/orders")).EnumerateArray().ToList();
        object Ticket(int? order) => new { customerId = customer, contactId = Id(contact), kind = "Request", priority = "Normal", subject = "Test talebi", description = "", assigneeId = me, dueOn = ErpServer.Today, orderId = order, lotNumber = "" };
        Assert.Equal("ticket_invalid", await Problem(await sales.PostAsJsonAsync("/api/crm/tickets", Ticket(Id(orders.First(o => o.GetProperty("customerId").GetInt32() != customer))))));
        var ticket = Id(await Post(sales, "/crm/tickets", Ticket(Id(orders.First(o => o.GetProperty("customerId").GetInt32() == customer)))));
        await Post(sales, $"/crm/tickets/{ticket}/comments", new { text = "Arandı" });
        Assert.Equal("ticket_resolution", await Problem(await sales.PostAsJsonAsync($"/api/crm/tickets/{ticket}/status", new { status = "Closed", resolution = " " })));
        await Post(sales, $"/crm/tickets/{ticket}/status", new { status = "Closed", resolution = "Çözüldü" });
        Assert.Equal("ticket_closed", await Problem(await sales.PutAsJsonAsync($"/api/crm/tickets/{ticket}", Ticket(null))));

        // A deleted contact leaves the conversation, and nothing personal in the log.
        (await sales.DeleteAsync($"/api/crm/contacts/{Id(contact)}")).EnsureSuccessStatusCode();
        var said = Find((await Card()).GetProperty("activities"), "text", "Test görüşmesi");
        Assert.Equal(JsonValueKind.Null, said.GetProperty("contact").ValueKind);
        var log = (await Get(admin, "/logs/changes")).GetRawText();
        Assert.Contains("Test talebi", log);
        Assert.DoesNotContain("kisi@example.com", log);
        Assert.DoesNotContain("Test Ki", log);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("production")).GetAsync("/api/crm")).StatusCode);
    }

    [Fact]
    public async Task The_ledger_follows_the_documents_and_agrees_with_the_money_screen()
    {
        var finance = await server.SignIn("finance");
        var accounts = (await Get(finance, "/accounting")).GetProperty("accounts").EnumerateArray().ToDictionary(a => Id(a), a => a.GetProperty("code").GetString()!);
        int Account(string code) => accounts.Single(a => a.Value == code).Key;
        async Task PostAll() => await Post(finance, "/accounting/post", new { sources = Array.Empty<string>() });
        async Task<List<JsonElement>> Waiting() => (await Get(finance, "/accounting")).GetProperty("proposals").EnumerateArray().ToList();

        // Both sides of the ledger are equal, and each customer and supplier has the same balance as on the money screen.
        async Task Agrees()
        {
            var entries = (await Get(finance, "/accounting/entries?from=2026-01-01&to=2027-12-31")).EnumerateArray().ToList();
            Assert.All(entries, e => Assert.Equal(0, e.GetProperty("lines").EnumerateArray().Sum(l => l.GetProperty("amount").GetDecimal())));
            static int? Party(JsonElement e, string field) => e.GetProperty(field).ValueKind == JsonValueKind.Null ? null : e.GetProperty(field).GetInt32();
            var ledger = entries.SelectMany(e => e.GetProperty("lines").EnumerateArray()).Where(l => accounts[l.GetProperty("accountId").GetInt32()] is "120" or "320" or "340" or "159")
                .GroupBy(l => (Party(l, "customerId"), Party(l, "supplierId"), Currency: l.GetProperty("currency").GetString()!))
                .Select(g => (g.Key, Amount: g.Sum(l => l.GetProperty(g.Key.Currency == "TRY" ? "amount" : "currencyAmount").GetDecimal()) * (g.Key.Item1 is null ? -1 : 1))).Where(x => x.Amount != 0).ToDictionary(x => x.Key, x => x.Amount);
            var money = (await Get(finance, "/money")).GetProperty("accounts").EnumerateArray().Where(a => a.GetProperty("balance").GetDecimal() != 0)
                .ToDictionary(a => (Party(a, "customerId"), Party(a, "supplierId"), a.GetProperty("currency").GetString()!), a => a.GetProperty("balance").GetDecimal());
            Assert.Equal(money.OrderBy(x => x.Key.ToString()), ledger.OrderBy(x => x.Key.ToString()));
        }

        // A bill without a purchase order waits until somebody says what it was for.
        var supplier = (await Get(finance, "/meta")).GetProperty("suppliers")[0].GetProperty("id").GetInt32();
        object Bill(string number, string currency, decimal net, decimal vat) => new { number, customerId = (int?)null, supplierId = supplier, purchaseOrderId = (int?)null, date = ErpServer.Today, dueDate = ErpServer.Today, currency, net, vat, note = "" };
        var bill = Id(await Post(finance, "/money/bills", Bill("KIRA-1", "TRY", 1000, 200)));
        foreach (var waiting in (await Waiting()).Where(p => p.GetProperty("problem").GetString() == "account_missing"))
            (await finance.PutAsJsonAsync($"/api/accounting/bills/{waiting.GetProperty("billId").GetInt32()}/account", new { accountId = Account("770") })).EnsureSuccessStatusCode();
        // A euro bill that is paid in lira.
        var euro = Id(await Post(finance, "/money/bills", Bill("EUR-1", "EUR", 100, 0)));
        (await finance.PutAsJsonAsync($"/api/accounting/bills/{euro}/account", new { accountId = Account("150") })).EnsureSuccessStatusCode();
        await Post(finance, "/money/payments", new { incoming = false, customerId = (int?)null, supplierId = supplier, date = ErpServer.Today, amount = 5300, currency = "TRY", method = "Transfer", reference = "", note = "", uses = new[] { new { kind = "Bill", id = euro, amount = 100, taken = 5300 } } });
        await PostAll();
        Assert.Empty(await Waiting());
        await Agrees();

        // A cancelled document is reversed, never deleted.
        await Post(finance, $"/money/bills/{bill}/cancel", new { });
        var correction = Assert.Single(await Waiting());
        Assert.Empty(correction.GetProperty("lines").EnumerateArray());
        await PostAll();
        await Agrees();

        // December is over, so it can be closed. After that nothing gets into it, until it is opened again.
        object Entry(string date, decimal credit, string other = "100") => new { date, text = "Test", lines = new[] { new { accountId = Account("770"), debit = 50m, credit = 0m, currency = "TRY", currencyAmount = 0 }, new { accountId = Account(other), debit = 0m, credit, currency = "TRY", currencyAmount = 0 } } };
        Assert.Equal("entry_balance", await Problem(await finance.PostAsJsonAsync("/api/accounting/entries", Entry("2026-12-15", 40))));
        Assert.Equal("entry_party", await Problem(await finance.PostAsJsonAsync("/api/accounting/entries", Entry("2026-12-15", 50, "320"))));
        await Post(finance, "/accounting/entries", Entry("2026-12-15", 50));
        var preview = await Get(finance, "/accounting/close");
        Assert.Equal(("2026-12-01", JsonValueKind.Null), (preview.GetProperty("month").GetString(), preview.GetProperty("blocked").ValueKind));
        await Post(finance, "/accounting/close", new { });
        await Agrees();
        Assert.Equal("month_open", await Problem(await finance.PostAsJsonAsync("/api/accounting/close", new { })));
        Assert.Equal("entry_date", await Problem(await finance.PostAsJsonAsync("/api/accounting/entries", Entry("2026-12-15", 50))));
        var december = (await Get(finance, "/accounting/balances?from=2026-12-01&to=2026-12-31")).EnumerateArray().ToDictionary(b => accounts[b.GetProperty("accountId").GetInt32()], b => b.GetProperty("opening").GetDecimal() + b.GetProperty("debit").GetDecimal() - b.GetProperty("credit").GetDecimal());
        Assert.Equal(0, december.Values.Sum());
        Assert.Equal((0, 0), (december["191"], december["391"]));
        await Post(finance, "/accounting/reopen", new { });
        await Post(finance, "/accounting/entries", Entry("2026-12-16", 50));
        await Post(finance, "/accounting/close", new { });
        await Agrees();

        var csv = await finance.GetStringAsync("/api/accounting/journal.csv?from=2026-12-01&to=2026-12-31&lang=tr");
        Assert.Contains("\"770\";\"Genel Yönetim Giderleri\";;50,00;0,00;\"TRY\";", csv);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await server.SignIn("sales")).GetAsync("/api/accounting")).StatusCode);
    }

    [Fact]
    public async Task Every_change_and_sign_in_is_logged_and_nobody_can_edit_the_log()
    {
        var planning = await server.SignIn("planning");
        var admin = await server.SignIn("admin");
        var item = Find(await Get(planning, "/items"), "code", "SADDLE");
        (await planning.PutAsJsonAsync($"/api/items/{Id(item)}", new { code = "SADDLE", name = "Sele", nameEn = "Saddle", type = "Buy", stockUnit = "adet", wholeUnits = true, weightKg = 0.5, safetyStock = 12, inboundDays = 1, homePlaceId = item.GetProperty("homePlaceId").GetInt32() })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await planning.GetAsync("/api/logs/changes")).StatusCode);
        var entry = (await Get(admin, "/logs/changes?entity=ItemRow&text=saddle")).GetProperty("entries")[0];
        Assert.Equal(("Demo Planlama", "Changed", "SADDLE"), (entry.GetProperty("by").GetString(), entry.GetProperty("action").GetString(), entry.GetProperty("label").GetString()));
        var field = Assert.Single(entry.GetProperty("fields").EnumerateArray());
        Assert.Equal(("SafetyStock", "0", "12"), (field.GetProperty("field").GetString(), field.GetProperty("old").GetString(), field.GetProperty("new").GetString()));

        await server.CreateClient().PostAsJsonAsync("/api/login", new { email = "intruder@demo.local", password = "x" });
        await planning.PostAsync("/api/logout", null);
        var events = (await Get(admin, "/logs/sign-ins")).GetProperty("entries").EnumerateArray().Select(e => (e.GetProperty("email").GetString(), e.GetProperty("event").GetString())).ToList();
        Assert.Contains(("intruder@demo.local", "refused"), events);
        Assert.Contains(("planning@demo.local", "signed_out"), events);

        await Post(admin, "/users", new { email = "log@demo.local", name = "Log Test", role = "Sales", password = "a-secret-word" });
        Assert.DoesNotContain("AQAAAA", (await Get(admin, "/logs/changes?entity=AppUser")).GetRawText()); // no password hash
        using var scope = server.Services.CreateScope();
        await Assert.ThrowsAsync<PostgresException>(() => scope.ServiceProvider.GetRequiredService<ErpDb>().Changes.ExecuteDeleteAsync());
    }

    [Fact]
    public async Task A_price_list_can_end_and_warns_before_it_does()
    {
        var planning = await server.SignIn("planning");
        var bar = await ItemId(planning, "HANDLEBAR");
        var part = Find((await Get(planning, $"/items/{bar}/card")).GetProperty("suppliers"), "supplierItemCode", "GDN-60");
        await Post(planning, $"/supplier-parts/{Id(part)}/prices", new { minQuantity = 0, price = 300, currency = "TRY", validFrom = ErpServer.Today, lastDay = ErpServer.Today.AddDays(20) });
        var warning = (await Get(planning, "/prices/expiring")).EnumerateArray().Single(w => w.GetProperty("itemId").GetInt32() == bar);
        Assert.Equal((ErpServer.Today.AddDays(20).ToString("yyyy-MM-dd"), false), (warning.GetProperty("lastDay").GetString(), warning.GetProperty("expired").GetBoolean()));
        await Post(planning, $"/supplier-parts/{Id(part)}/prices", new { minQuantity = 0, price = 310, currency = "TRY", validFrom = ErpServer.Today.AddDays(21) });
        Assert.DoesNotContain((await Get(planning, "/prices/expiring")).EnumerateArray(), w => w.GetProperty("itemId").GetInt32() == bar);
    }
}

internal static class Bodies
{
    /// <summary>The same request with one more field.</summary>
    public static JsonObject With(this object body, string name, object value)
    {
        var json = JsonSerializer.SerializeToNode(body)!.AsObject();
        json[name] = JsonSerializer.SerializeToNode(value);
        return json;
    }
}
