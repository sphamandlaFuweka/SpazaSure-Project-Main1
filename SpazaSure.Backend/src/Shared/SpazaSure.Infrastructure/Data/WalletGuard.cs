using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// The checks a shop chose for its wallet (see <see cref="ShopWalletSettings"/>): the wallet PIN,
/// the daily limit on money leaving the wallet, and the password check on large withdrawals.
/// </summary>
public static class WalletGuard
{
    /// <summary>Withdrawals of this much or more need the account password when the shop turned that on.</summary>
    public const decimal LargeWithdrawal = 1_000m;
    public const decimal MinimumDailyLimit = 50m;
    public const decimal MaximumDailyLimit = 1_000_000m;
    /// <summary>Wrong PINs in a row before withdrawals are locked for <see cref="PinLockout"/>.</summary>
    public const int MaxPinAttempts = 5;
    public static readonly TimeSpan PinLockout = TimeSpan.FromMinutes(30);

    private const int Iterations = 100_000;

    /// <summary>Ledger entries that count as money leaving (or coming back to) the wallet.</summary>
    private static readonly string[] SpendTypes =
    [
        ShopWallet.Entry.OrderPayment, ShopWallet.Entry.OrderRefund,
        ShopWallet.Entry.WithdrawalDebit, ShopWallet.Entry.WithdrawalReversal,
        ShopWallet.Entry.GroupBuyPayment, ShopWallet.Entry.GroupBuyRefund,
    ];

    public static Task<ShopWalletSettings?> LoadAsync(SpazaSureDbContext db, Guid shopId, CancellationToken ct = default) =>
        db.ShopWalletSettings.FirstOrDefaultAsync(w => w.ShopId == shopId, ct);

    /// <summary>A PIN is 4 to 6 digits, and not one digit repeated or a simple run like 1234.</summary>
    public static string? PinProblem(string? pin)
    {
        if (pin is null || pin.Length is < 4 or > 6 || !pin.All(char.IsAsciiDigit))
            return "Your wallet PIN must be 4 to 6 digits.";
        if (pin.Distinct().Count() == 1 || "0123456789".Contains(pin) || "9876543210".Contains(pin))
            return "Choose a PIN that is harder to guess than repeated or consecutive digits.";
        return null;
    }

    public static string HashPin(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool PinMatches(string? stored, string? pin)
    {
        if (stored is null || string.IsNullOrEmpty(pin)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iterations)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    /// <summary>
    /// Checks the PIN and counts wrong ones; too many lock withdrawals for a while. Returns null
    /// when the PIN is right (or none is set), otherwise what to tell the shop. Does not save.
    /// </summary>
    public static string? CheckPin(ShopWalletSettings? settings, string? pin, DateTime now)
    {
        if (settings?.PinHash is null) return null;
        if (settings.PinLockedUntil is { } until && until > now)
            return $"Too many wrong PINs. Try again after {until.AddHours(2):HH:mm}.";
        if (string.IsNullOrEmpty(pin)) return "Enter your wallet PIN.";
        if (PinMatches(settings.PinHash, pin))
        {
            settings.PinFailedAttempts = 0;
            settings.PinLockedUntil = null;
            return null;
        }
        settings.PinFailedAttempts++;
        if (settings.PinFailedAttempts >= MaxPinAttempts)
        {
            settings.PinFailedAttempts = 0;
            settings.PinLockedUntil = now.Add(PinLockout);
            return $"Too many wrong PINs. Withdrawals are locked for {PinLockout.TotalMinutes:0} minutes.";
        }
        var left = MaxPinAttempts - settings.PinFailedAttempts;
        return $"Wrong PIN. {left} {(left == 1 ? "try" : "tries")} left.";
    }

    /// <summary>Midnight today in South Africa (UTC+2, no daylight saving), as UTC.</summary>
    public static DateTime StartOfTodayUtc(DateTime utcNow) => utcNow.AddHours(2).Date.AddHours(-2);

    /// <summary>What has left the wallet today (orders, group buys and withdrawals, less refunds).</summary>
    public static async Task<decimal> SpentTodayAsync(SpazaSureDbContext db, Guid shopId, DateTime utcNow, CancellationToken ct = default)
    {
        var since = StartOfTodayUtc(utcNow);
        var net = await db.ShopWalletLedgerEntries
            .Where(e => e.ShopId == shopId && e.CreatedAt >= since && SpendTypes.Contains(e.Type))
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        return Math.Max(-net, 0m);
    }

    /// <summary>
    /// Null when <paramref name="spentToday"/> (already including what is being paid now) is within the
    /// shop's daily limit; otherwise what to tell the shop.
    /// </summary>
    public static string? LimitProblem(ShopWalletSettings? settings, decimal spentToday, decimal paying)
    {
        if (settings?.DailyLimit is not { } limit || spentToday <= limit) return null;
        var before = Math.Max(spentToday - paying, 0m);
        var left = Math.Max(limit - before, 0m);
        return $"This goes over your daily wallet limit of R{limit:N2}. You can still use R{left:N2} today. "
            + "Change the limit under Wallet settings.";
    }
}
