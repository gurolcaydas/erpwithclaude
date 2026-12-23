namespace Erp.Core;

/// <summary>Delivery terms: who pays for which part of the journey.</summary>
public enum Incoterm { EXW, FCA, FOB, CFR, CPT, CIF, CIP, DAP, DPU, DDP }

public static class IncotermRules
{
    /// <summary>Transport to the port or carrier, and export customs.</summary>
    public static bool SellerPaysOrigin(this Incoterm t) => t != Incoterm.EXW;
    public static bool SellerPaysFreight(this Incoterm t) => t >= Incoterm.CFR;
    public static bool SellerPaysInsurance(this Incoterm t) => t >= Incoterm.CIF;
    /// <summary>Import duty and customs clearance at the destination.</summary>
    public static bool SellerPaysImport(this Incoterm t) => t == Incoterm.DDP;
}

/// <summary>Every cost between our door and the customer, whoever pays it. Amounts are for the whole order.</summary>
/// <param name="Origin">Transport to the port, and export customs fees.</param>
/// <param name="ImportDutyPct">Duty and extra taxes in the customer's country, on the goods value.</param>
public sealed record DeliveryCharges(
    Incoterm Terms, string Currency, decimal Origin, decimal Freight, decimal Insurance, decimal ImportDutyPct, decimal ImportFees)
{
    public static readonly DeliveryCharges None = new(Incoterm.EXW, "TRY", 0, 0, 0, 0, 0);
}

/// <summary>The part of the charges we pay under the agreed terms, in TRY.</summary>
public sealed record SellingCost(decimal Origin, decimal Freight, decimal Insurance, decimal ImportDuty, decimal ImportFees)
{
    public decimal Total => Origin + Freight + Insurance + ImportDuty + ImportFees;
}
