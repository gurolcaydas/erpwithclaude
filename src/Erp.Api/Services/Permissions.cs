using System.Security.Claims;

namespace Erp.Api;

public enum Role { Admin, Planning, Production, SupplyChain, Sales, Warehouse, Finance, Quality, Maintenance }

public enum Permission
{
    EditProducts, CreateOrders, DeliverOrders, CreateJobs, ReportJobs, CreatePurchases, UpdateShipments,
    ReceiveGoods, EditCalendar, ViewPurchasePrices, ViewCosts, ViewPay, ManageUsers,
    ManageCustomers, ManageSuppliers, ManageRates, ManageCompany, CreateInvoices, AdjustStock, ViewLog, ManageMoney, InspectGoods, ReceiveReturns, ManageSalesPrices, ManageMaintenance, ManageCrm, ManageAccounting, ImportData,
    MoveStock, ManageSubcontracting, RequestPurchases, ManageForecast, ScheduleJobs, ManageCosts,
}

/// <summary>What each role may do. Everyone who is signed in can see the plan, stock and jobs.</summary>
public static class Permissions
{
    public static readonly IReadOnlyDictionary<Role, IReadOnlySet<Permission>> ByRole = new Dictionary<Role, IReadOnlySet<Permission>>
    {
        [Role.Admin] = Enum.GetValues<Permission>().ToHashSet(),
        [Role.Planning] = Set(Permission.EditProducts, Permission.EditCalendar, Permission.ViewPurchasePrices, Permission.ViewCosts, Permission.ManageSuppliers, Permission.RequestPurchases, Permission.ManageForecast, Permission.ScheduleJobs),
        [Role.Production] = Set(Permission.ScheduleJobs, Permission.CreateJobs, Permission.ReportJobs, Permission.EditCalendar, Permission.ManageMaintenance, Permission.ManageSubcontracting, Permission.RequestPurchases),
        [Role.SupplyChain] = Set(Permission.CreatePurchases, Permission.UpdateShipments, Permission.ReceiveGoods, Permission.ViewPurchasePrices, Permission.ManageSuppliers, Permission.ManageSubcontracting, Permission.RequestPurchases),
        [Role.Sales] = Set(Permission.CreateOrders, Permission.ViewCosts, Permission.ManageCustomers, Permission.ReceiveReturns, Permission.ManageSalesPrices, Permission.ManageCrm, Permission.ManageForecast),
        [Role.Warehouse] = Set(Permission.ReceiveGoods, Permission.DeliverOrders, Permission.AdjustStock, Permission.ReceiveReturns, Permission.MoveStock, Permission.RequestPurchases),
        [Role.Finance] = Set(Permission.ViewPurchasePrices, Permission.ViewCosts, Permission.ViewPay, Permission.ManageCustomers, Permission.ManageRates, Permission.ManageCompany, Permission.CreateInvoices, Permission.ManageMoney, Permission.ManageSalesPrices, Permission.ManageCrm, Permission.ManageAccounting, Permission.ManageCosts),
        [Role.Quality] = Set(Permission.InspectGoods, Permission.ManageCrm),
        [Role.Maintenance] = Set(Permission.ManageMaintenance, Permission.RequestPurchases),
    };

    private static HashSet<Permission> Set(params Permission[] p) => [.. p];

    public static bool Can(this ClaimsPrincipal user, Permission permission) =>
        Enum.TryParse<Role>(user.FindFirstValue(ClaimTypes.Role), out var role) && ByRole[role].Contains(permission);

    public static string DisplayName(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Name) ?? "?";

    public static TBuilder Requires<TBuilder>(this TBuilder builder, Permission permission) where TBuilder : IEndpointConventionBuilder => builder.RequiresOneOf(permission);

    public static TBuilder RequiresOneOf<TBuilder>(this TBuilder builder, params Permission[] permissions) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(p => p.RequireAuthenticatedUser().RequireAssertion(c => permissions.Any(c.User.Can)));
}
