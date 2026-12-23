using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
public sealed class ErpServer : WebApplicationFactory<Program>
{
    public const string Password = "test-password-1";
    public static readonly DateOnly Today = new(2027, 1, 4);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connection = Environment.GetEnvironmentVariable("ERP_TEST_DB") ?? "Host=localhost;Database=erp_test;Username=erp;Password=erp";
        if (new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test") != true) throw new InvalidOperationException("The test database name must end in _test");
        using (var db = new ErpDb(new DbContextOptionsBuilder<ErpDb>().UseNpgsql(connection).Options)) db.Database.EnsureDeleted();
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Erp", connection);
        builder.UseSetting("Demo:Password", Password);
        builder.UseSetting("LoginAttemptsPerMinute", "1000");
        builder.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(new FixedClock()));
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

public class ApiTests(ErpServer server) : IClassFixture<ErpServer>
{
    private static async Task<JsonElement> Get(HttpClient c, string path) => await c.GetFromJsonAsync<JsonElement>("/api" + path);

    private static async Task<int> ItemId(HttpClient c, string code) =>
        (await Get(c, "/items")).EnumerateArray().Single(i => i.GetProperty("code").GetString() == code).GetProperty("id").GetInt32();

    private static async Task<string?> Problem(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    [Fact]
    public async Task Nothing_is_visible_without_signing_in()
    {
        var client = server.CreateClient();
        foreach (var path in (string[])["/plan", "/items", "/orders", "/jobs", "/purchases", "/users", "/meta"])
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
        Assert.Equal(7, (await Get(await server.SignIn("finance"), "/employees/pay")).GetArrayLength());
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
        var body = new { supplierId = supplier.GetProperty("id").GetInt32(), routeId = supplier.GetProperty("routes")[0].GetProperty("id").GetInt32(), lines = new[] { new { itemId = steel, quantity = 130, boughtFor = "SO-1002" } } };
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
        using var scope = server.Services.CreateScope();
        Assert.Equal(ErpServer.Today, (await scope.ServiceProvider.GetRequiredService<ErpDb>().BomLines.SingleAsync(b => b.Id == id)).ValidTo);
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
}
