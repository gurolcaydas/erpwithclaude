using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Erp.Api;
using Erp.Api.Data;
using Erp.Api.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<ErpDb>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Erp")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<PlanningService>();
builder.Services.AddScoped<DocumentBuilder>();
builder.Services.AddScoped<MoneyService>();
builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<BomService>();
builder.Services.AddScoped<PurchaseService>();
builder.Services.AddScoped<JobCostService>();
builder.Services.AddScoped<CostService>();
builder.Services.AddScoped<ProfitService>();
builder.Services.AddScoped<EDocumentService>();
builder.Services.AddScoped<ExcelImport>();
builder.Services.AddScoped<ExcelTemplate>();
builder.Services.AddEDocumentGateway(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddExceptionHandler<RuleExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddAuthentication("cookie").AddCookie("cookie", o =>
{
    o.Cookie.Name = "erp";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(10);
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    // A changed role or a closed account takes effect at once, not when the cookie runs out.
    o.Events.OnValidatePrincipal = async c =>
    {
        var db = c.HttpContext.RequestServices.GetRequiredService<ErpDb>();
        var id = int.Parse(c.Principal!.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var role = c.Principal.FindFirst(System.Security.Claims.ClaimTypes.Role)!.Value;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.Active);
        if (user is null || user.Role.ToString() != role) c.RejectPrincipal();
    };
});
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(null);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("LoginAttemptsPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var api = app.MapGroup("/api").RequireAuthorization();
api.MapAuth();
api.MapDashboard();
api.MapProducts();
api.MapPlan();
api.MapSchedule();
api.MapOrders();
api.MapQuotes();
api.MapSimulation();
api.MapPrices();
api.MapEDocuments();
api.MapMoney();
api.MapStock();
api.MapWarehouses();
api.MapSubcontracting();
api.MapPurchaseRequests();
api.MapForecast();
api.MapScan();
api.MapReports();
api.MapCosts();
api.MapMaintenance();
api.MapCrm();
api.MapAccounting();
api.MapRecords();
api.MapImport();
api.MapLogs();
api.MapSupply();
api.MapJobs();
app.MapFallback("/api/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ErpDb>();
    await db.Database.MigrateAsync();
    if (app.Configuration["Demo:Password"] is { Length: > 0 } password)
    {
        var (planning, hasher) = (scope.ServiceProvider.GetRequiredService<PlanningService>(), scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>());
        if (app.Configuration["Demo:Start"] == "empty") await DemoData.SeedEmpty(db, planning, hasher, password);
        else await DemoData.Seed(db, planning, hasher, password);
    }
}
app.Run();

public partial class Program;
