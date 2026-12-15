using SpazaSure.Shared.Models;

namespace SpazaSure.Infrastructure.Entities;

public class Supplier : BaseEntity, IHasIdentityCheck
{
    public Guid UserId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string? RegistrationNumber { get; set; }
    public string? VatNumber { get; set; }
    public string ContactPerson { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Province { get; set; }
    public string? PostalCode { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string Tier { get; set; } = "basic";            // basic, bronze, silver, gold
    public string Status { get; set; } = "pending";
    /// <summary>
    /// When an admin accepted this supplier's request to join. Suppliers sign up by requesting
    /// access and can't sign in to the portal until then. Separate from Status, which tracks
    /// business verification (done after signing in).
    /// </summary>
    public DateTime? AccessApprovedAt { get; set; }
    public decimal CommissionRate { get; set; } = 5.00m;
    public string? BankName { get; set; }
    public string? BankAccount { get; set; }
    public string? BankBranchCode { get; set; }
    /// <summary>Paystack transfer recipient for these bank details; cleared when they change.</summary>
    public string? PaystackRecipientCode { get; set; }
    /// <summary>Paystack split subaccount for these bank details; cleared when they change.</summary>
    public string? PaystackSubaccountCode { get; set; }
    public string? LogoUrl { get; set; }
    /// <summary>Business check with Didit (CIPC registration, directors, sanctions).</summary>
    public string? IdentityCheckSessionId { get; set; }
    /// <summary>Didit session status, e.g. "Approved", "Declined", "In Review", "In Progress".</summary>
    public string? IdentityCheckStatus { get; set; }
    /// <summary>Didit's warnings for the admin, one per line.</summary>
    public string? IdentityCheckNotes { get; set; }
    public DateTime? IdentityCheckUpdatedAt { get; set; }

    public User User { get; set; } = null!;
    public ICollection<Product> Products { get; set; } = [];
    public ICollection<SupplierDocument> Documents { get; set; } = [];
    /// <summary>Warehouses and depots the supplier also delivers from, besides the head office address above.</summary>
    public ICollection<SupplierBranch> Branches { get; set; } = [];
}

/// <summary>
/// A warehouse or depot a supplier delivers from, e.g. its Durban, Johannesburg and Cape Town
/// warehouses. Shops near any active branch can buy from the supplier.
/// </summary>
public class SupplierBranch : BaseEntity
{
    public Guid SupplierId { get; set; }
    /// <summary>What the supplier calls it, e.g. "Durban warehouse".</summary>
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Province { get; set; } = string.Empty;
    public string? PostalCode { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    /// <summary>A paused branch serves no shops until it is switched back on.</summary>
    public bool IsActive { get; set; } = true;

    public Supplier Supplier { get; set; } = null!;
}

/// <summary>
/// How much of a product one branch holds. Product.StockQty stays the supplier's total; the head
/// office holds whatever isn't at a branch. A product with no rows isn't tracked per branch, so
/// every location can ship it.
/// </summary>
public class ProductBranchStock : BaseEntity
{
    public Guid ProductId { get; set; }
    public Guid SupplierBranchId { get; set; }
    public int StockQty { get; set; }

    public Product Product { get; set; } = null!;
    public SupplierBranch SupplierBranch { get; set; } = null!;
}
