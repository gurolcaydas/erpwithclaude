using System.Security.Claims;

namespace Erp.Api.Endpoints;

/// <summary>A factory's own data from one Excel file.</summary>
public static class ImportEndpoints
{
    private const int MaxFileBytes = 10 * 1024 * 1024;

    public static void MapImport(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/import").Requires(Permission.ImportData);
        g.MapGet("/file.xlsx", async (string? lang, bool? data, ExcelTemplate template) =>
        {
            var english = lang == "en";
            var name = (english, data == true) switch { (true, true) => "erp-data", (true, _) => "erp-template", (_, true) => "erp-veriler", _ => "erp-sablon" };
            return Results.File(await template.Write(english, data == true), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
        });
        g.MapGet("/sheets", (string? lang) => ExcelSheets.All.ToDictionary(s => s.Key, s => new { Title = s.Title(lang == "en"), Columns = s.Columns.ToDictionary(c => c.Key, c => c.Title(lang == "en")) }));
        // Without save it only says what would happen.
        g.MapPost("", async (bool? save, HttpRequest request, ExcelImport import, ClaimsPrincipal user) =>
            await import.Run(await ProductEndpoints.ReadFile(request, MaxFileBytes, "import_too_big"), save == true, user.DisplayName()));
    }
}
