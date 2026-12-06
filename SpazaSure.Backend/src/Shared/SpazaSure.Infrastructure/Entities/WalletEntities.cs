using SpazaSure.Shared.Models;

namespace SpazaSure.Infrastructure.Entities;

public class ShopWalletTransaction : BaseEntity
{
    public Guid ShopId { get; set; }
    public decimal Amount { get; set; }
    public string Type { get; set; } = "top_up";
    public string Status { get; set; } = "pending";
    public string Method { get; set; } = "eft";
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public DateTime? ApprovedAt { get; set; }
    // Where a withdrawal is paid to (withdrawals only)
    public string? BankName { get; set; }
    public string? AccountHolder { get; set; }
    public string? AccountNumber { get; set; }
    public string? BranchCode { get; set; }
    public SpazaShop Shop { get; set; } = null!;
}

/// <summary>
/// One movement on a shop's wallet. Amount is signed (credits positive, debits negative) and the
/// shop's balance is the sum of its entries. SourceId is the top-up, order or withdrawal it belongs to.
/// </summary>
public class ShopWalletLedgerEntry : BaseEntity
{
    public Guid ShopId { get; set; }
    public decimal Amount { get; set; }
    public string Type { get; set; } = "";
    public Guid? SourceId { get; set; }
    public string Description { get; set; } = "";
    public string? Reference { get; set; }
    public SpazaShop Shop { get; set; } = null!;
}
/// <summary>
/// A shop's own safety settings for its wallet: a PIN needed to withdraw, a daily cap on what can
/// leave the wallet, and an optional password check on large withdrawals. One row per shop,
/// created the first time the shop changes a setting.
/// </summary>
public class ShopWalletSettings : BaseEntity
{
    public Guid ShopId { get; set; }
    /// <summary>PBKDF2 hash of the wallet PIN; null when no PIN is set.</summary>
    public string? PinHash { get; set; }
    public int PinFailedAttempts { get; set; }
    /// <summary>Wrong PINs lock withdrawals until this time.</summary>
    public DateTime? PinLockedUntil { get; set; }
    /// <summary>Most that can leave the wallet in one day (orders paid from it and withdrawals); null for no limit.</summary>
    public decimal? DailyLimit { get; set; }
    /// <summary>Large withdrawals also need the account password.</summary>
    public bool PasswordForLargeWithdrawals { get; set; }
    public SpazaShop Shop { get; set; } = null!;
}
