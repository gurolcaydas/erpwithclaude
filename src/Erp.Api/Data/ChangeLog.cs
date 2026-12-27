using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Erp.Api.Data;

public record FieldChange(string Field, string? Old, string? New);

/// <summary>
/// Records every added, changed and deleted row together with the change itself, so neither can be saved without the other.
/// Bulk statements such as ExecuteUpdate go around this; do not use them for records people edit.
/// </summary>
public partial class ErpDb
{
    private const string Hidden = "•••";
    private static readonly HashSet<string> Secret = ["PasswordHash", "Content", "Xml"];
    private static readonly HashSet<string> Technical = ["Id", "Version"];
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    /// <summary>Off only while the sample data is loaded.</summary>
    public bool LogChanges { get; set; } = true;

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancel = default)
    {
        ChangeTracker.DetectChanges();
        var pending = !LogChanges ? [] : ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is not (ChangeEntry or SignInEntry or DocumentCounter or JournalLine or JobPlanLine or JobPart))
            .Select(e => (Entry: e, e.State, Old: e.State == EntityState.Added ? null : e.OriginalValues.Clone())).ToList();
        if (pending.Count == 0) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);

        // New rows only have their id after the first save.
        await using var tx = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancel) : null;
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);
        var by = http?.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user.DisplayName() : "System";
        foreach (var (entry, state, old) in pending)
        {
            var fields = new List<FieldChange>();
            foreach (var p in entry.Metadata.GetProperties().Where(p => !Technical.Contains(p.Name) && !p.IsShadowProperty()))
            {
                var before = old?[p];
                var after = state == EntityState.Deleted ? null : entry.CurrentValues[p];
                if (state == EntityState.Modified ? Equals(before, after) : IsEmpty(before) && IsEmpty(after)) continue;
                // The log is never changed, so it must not keep a person's details after they asked us to delete them.
                if (Secret.Contains(p.Name) || entry.Entity is Contact && p.Name is nameof(Contact.Name) or nameof(Contact.Email) or nameof(Contact.Phone) or nameof(Contact.Note)) fields.Add(new(p.Name, before is null ? null : Hidden, after is null ? null : Hidden));
                else fields.Add(new(p.Name, await Text(p, before, cancel), await Text(p, after, cancel)));
            }
            if (state == EntityState.Modified && fields.Count == 0) continue;
            Changes.Add(new ChangeEntry
            {
                At = DateTime.UtcNow, By = by, Entity = entry.Metadata.ClrType.Name, Fields = JsonSerializer.Serialize(fields, Json),
                EntityId = string.Join('/', entry.Metadata.FindPrimaryKey()!.Properties.Select(k => Plain(entry.CurrentValues[k]))),
                Label = await Label(entry, cancel), Action = state switch { EntityState.Added => ChangeAction.Added, EntityState.Deleted => ChangeAction.Deleted, _ => ChangeAction.Changed },
            });
        }
        await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);
        if (tx is not null) await tx.CommitAsync(cancel);
        return count;
    }

    private static bool IsEmpty(object? v) => v is null or "" or 0 or 0m or false;

    /// <summary>A reference to another record is written as that record's code or name, because a bare id tells nobody anything.</summary>
    private async Task<string?> Text(IProperty p, object? value, CancellationToken cancel)
    {
        if (value is null) return null;
        if (p.GetContainingForeignKeys().FirstOrDefault() is { } fk && await FindAsync(fk.PrincipalEntityType.ClrType, [value], cancel) is { } target) return await Label(Entry(target), cancel) is { Length: > 0 } name ? name : Plain(value);
        return Plain(value);
    }

    private async Task<string> Label(EntityEntry e, CancellationToken cancel)
    {
        // A step called "Packaging" says little without its job or product.
        if (e.Entity is JobStep s) return $"{await Text(e.Metadata.FindProperty(nameof(JobStep.JobId))!, s.JobId, cancel)} · {s.Name}";
        if (e.Entity is RoutingStepRow r) return $"{await Text(e.Metadata.FindProperty(nameof(RoutingStepRow.ItemId))!, r.ItemId, cancel)} · {r.Name}";
        if (e.Entity is BomVersion v) return $"{await Text(e.Metadata.FindProperty(nameof(BomVersion.ItemId))!, v.ItemId, cancel)} · v{v.Number}";
        if (e.Entity is StockPlace place) return (await FindAsync<Warehouse>([place.WarehouseId], cancel))!.Code + (place.Code == "" ? "" : $" / {place.Code}");
        if (e.Entity is BomLineRow line) return await Text(e.Metadata.FindProperty(nameof(BomLineRow.VersionId))!, line.VersionId, cancel) ?? "";
        if (e.Entity is StockMovement m) return await Text(e.Metadata.FindProperty(nameof(StockMovement.ItemId))!, m.ItemId, cancel) ?? "";
        if (e.Entity is SupplierOffer or SupplierOfferLine or PurchaseDecision) return await Parent(e, cancel);
        if (e.Entity is Activity a) return await Text(e.Metadata.FindProperty(nameof(Activity.CustomerId))!, a.CustomerId, cancel) ?? "";
        if (e.Entity is CostEntry c) return await Text(e.Metadata.FindProperty(nameof(CostEntry.DepartmentId))!, c.DepartmentId, cancel) ?? "";
        if (e.Entity is CostShareRow share) return await Text(e.Metadata.FindProperty(nameof(CostShareRow.FromDepartmentId))!, share.FromDepartmentId, cancel) ?? "";
        if (Name(e) is { } own) return own;
        return await Parent(e, cancel);
    }

    /// <summary>Lines, prices and wages have no name of their own, so use the record they belong to.</summary>
    private async Task<string> Parent(EntityEntry e, CancellationToken cancel)
    {
        foreach (var fk in e.Metadata.GetForeignKeys())
            if (e.CurrentValues[fk.Properties[0]] is { } id && await FindAsync(fk.PrincipalEntityType.ClrType, [id], cancel) is { } parent && await Label(Entry(parent), cancel) is { Length: > 0 } name) return name;
        return "";
    }

    private static string? Name(EntityEntry e) => new[] { "Number", "Code", "Reference", "Email", "Name", "CompanyName", "SupplierItemCode", "Currency", "Date" }
        .Select(n => e.Metadata.FindProperty(n)).Where(p => p is not null && !(e.Entity is StockMovement or TimeEntry or SupplierPrice or SalesPrice or PurchaseOrderLine or OrderCancellation or CancellationCharge or Data.EmployeePay or Activity or Contact))
        .Select(p => Plain(e.CurrentValues[p!])).FirstOrDefault(v => !string.IsNullOrEmpty(v));

    private static string? Plain(object? v) => v switch
    {
        null => null,
        decimal d => d.ToString("0.######", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime { Kind: DateTimeKind.Utc } d => TimeZoneInfo.ConvertTimeFromUtc(d, PlanningService.Istanbul).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };
}
