using SpazaSure.Shared.Models;

namespace SpazaSure.Infrastructure.Entities;

/// <summary>
/// One product check by anyone (shopper, shop owner, supplier): a barcode, QR or typed code,
/// or packaging photos, and what SpazaSure found. Kept for the admin scan history and so
/// people can see their own checks. Points for shoppers are kept separately (CustomerScanEvent).
/// </summary>
public class ScanRecord : BaseEntity
{
    /// <summary>Who scanned; null when the account was deleted.</summary>
    public Guid? UserId { get; set; }
    /// <summary>customer, spaza_owner, supplier or admin</summary>
    public string? Role { get; set; }
    /// <summary>code (barcode, QR or typed) or packaging (photos)</summary>
    public string Method { get; set; } = "code";
    public string? Code { get; set; }
    public Guid? ProductId { get; set; }
    public string? ProductName { get; set; }
    /// <summary>Where the answer came from: spazasure, spazasure_unit, open_food_facts, not_registered, packaging_ai...</summary>
    public string? Source { get; set; }
    /// <summary>genuine, recalled, unknown, invalid_pin... (code checks)</summary>
    public string? Verdict { get; set; }
    /// <summary>low, medium, high or unknown</summary>
    public string? RiskLevel { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public User? User { get; set; }
}
