using System.Security.Claims;

namespace Erp.Api;

public enum Role { Admin, Planning, Production, SupplyChain, Sales, Warehouse, Finance }

public enum Permission
{
    EditProducts, CreateOrders, DeliverOrders, CreateJobs, ReportJobs, CreatePurchases, UpdateShipments,
    ReceiveGoods, EditCalendar, ViewPurchasePrices, ViewCosts, ViewPay, ManageUsers,
}

/// <summary>What each role may do. Everyone who is signed in can see the plan, stock and jobs.</summary>
public static class Permissions
{
    public static readonly IReadOnlyDictionary<Role, IReadOnlySet<Permission>> ByRole = new Dictionary<Role, IReadOnlySet<Permission>>
    {
        [Role.Admin] = Enum.GetValues<Permission>().ToHashSet(),
        [Role.Planning] = Set(Permission.EditProducts, Permission.EditCalendar, Permission.ViewPurchasePrices, Permission.ViewCosts),
        [Role.Production] = Set(Permission.CreateJobs, Permission.ReportJobs, Permission.EditCalendar),
        [Role.SupplyChain] = Set(Permission.CreatePurchases, Permission.UpdateShipments, Permission.ReceiveGoods, Permission.ViewPurchasePrices),
        [Role.Sales] = Set(Permission.CreateOrders, Permission.ViewCosts),
        [Role.Warehouse] = Set(Permission.ReceiveGoods, Permission.DeliverOrders),
        [Role.Finance] = Set(Permission.ViewPurchasePrices, Permission.ViewCosts, Permission.ViewPay),
    };

    private static HashSet<Permission> Set(params Permission[] p) => [.. p];

    public static bool Can(this ClaimsPrincipal user, Permission permission) =>
        Enum.TryParse<Role>(user.FindFirstValue(ClaimTypes.Role), out var role) && ByRole[role].Contains(permission);

    public static string DisplayName(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Name) ?? "?";

    public static TBuilder Requires<TBuilder>(this TBuilder builder, Permission permission) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(p => p.RequireAuthenticatedUser().RequireAssertion(c => c.User.Can(permission)));
}
