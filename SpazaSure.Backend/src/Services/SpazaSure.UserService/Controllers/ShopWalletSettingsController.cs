using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;

namespace SpazaSure.UserService.Controllers;

/// <summary>
/// The shop's wallet settings: wallet PIN (needed to withdraw), daily limit on money leaving the
/// wallet, password check on large withdrawals, wallet alerts on the phone, and the linked bank
/// account (the payout account saved under Billing).
/// </summary>
[ApiController]
[Route("api/shop/wallet/settings")]
[Authorize(Roles = "spaza_owner")]
public class ShopWalletSettingsController(SpazaSureDbContext db, EventPublisher events) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var shop = await db.SpazaShops.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop not found."));
        return Ok(ApiResponse<object>.Ok(await ShapeAsync(shop.Id, ct)));
    }

    /// <summary>Sets or changes the wallet PIN. A new PIN needs the account password; a change needs the old PIN or the password.</summary>
    [HttpPut("pin")]
    public async Task<IActionResult> SetPin([FromBody] WalletPinRequest req, CancellationToken ct)
    {
        if (WalletGuard.PinProblem(req.NewPin) is { } problem) return BadRequest(ApiResponse.Fail(problem));
        var (shop, settings, user) = await LoadAsync(ct);
        if (shop is null || user is null) return NotFound(ApiResponse.Fail("Shop not found."));

        var passwordOk = PasswordMatches(user, req.Password);
        if (settings.PinHash is null)
        {
            if (!passwordOk) return BadRequest(ApiResponse.Fail("Enter your account password to set a wallet PIN."));
        }
        else if (!passwordOk)
        {
            if (WalletGuard.CheckPin(settings, req.CurrentPin, DateTime.UtcNow) is { } wrong)
            {
                await db.SaveChangesAsync(ct);
                return BadRequest(ApiResponse.Fail(wrong));
            }
        }

        var isNew = settings.PinHash is null;
        settings.PinHash = WalletGuard.HashPin(req.NewPin!);
        settings.PinFailedAttempts = 0;
        settings.PinLockedUntil = null;
        settings.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        events.PublishNotification(UserId.ToString(), "account", isNew ? "Wallet PIN set" : "Wallet PIN changed",
            "Your SpazaSure wallet PIN was " + (isNew ? "set" : "changed") + ". If this wasn't you, change your password and contact SpazaSure.");
        return Ok(ApiResponse<object>.Ok(await ShapeAsync(shop.Id, ct), isNew ? "Wallet PIN set." : "Wallet PIN changed."));
    }

    /// <summary>Removes the wallet PIN; needs the account password.</summary>
    [HttpPost("pin/remove")]
    public async Task<IActionResult> RemovePin([FromBody] WalletPasswordRequest req, CancellationToken ct)
    {
        var (shop, settings, user) = await LoadAsync(ct);
        if (shop is null || user is null) return NotFound(ApiResponse.Fail("Shop not found."));
        if (!PasswordMatches(user, req.Password)) return BadRequest(ApiResponse.Fail("That password is not right."));
        settings.PinHash = null;
        settings.PinFailedAttempts = 0;
        settings.PinLockedUntil = null;
        settings.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        events.PublishNotification(UserId.ToString(), "account", "Wallet PIN removed",
            "Your SpazaSure wallet PIN was removed. If this wasn't you, change your password and contact SpazaSure.");
        return Ok(ApiResponse<object>.Ok(await ShapeAsync(shop.Id, ct), "Wallet PIN removed."));
    }

    /// <summary>
    /// Sets the daily limit (null removes it). Lowering it is always allowed; raising or removing it
    /// needs the PIN when one is set, so someone holding an unlocked phone can't lift it.
    /// </summary>
    [HttpPut("daily-limit")]
    public async Task<IActionResult> SetDailyLimit([FromBody] WalletDailyLimitRequest req, CancellationToken ct)
    {
        if (req.Limit is { } l && (l < WalletGuard.MinimumDailyLimit || l > WalletGuard.MaximumDailyLimit || decimal.Round(l, 2) != l))
            return BadRequest(ApiResponse.Fail(
                $"The daily limit must be between R{WalletGuard.MinimumDailyLimit:N0} and R{WalletGuard.MaximumDailyLimit:N0}."));
        var (shop, settings, _) = await LoadAsync(ct);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop not found."));

        var loosening = req.Limit is null ? settings.DailyLimit is not null : settings.DailyLimit is { } old && req.Limit > old;
        if (loosening && WalletGuard.CheckPin(settings, req.Pin, DateTime.UtcNow) is { } wrong)
        {
            await db.SaveChangesAsync(ct);
            return BadRequest(ApiResponse.Fail(wrong));
        }
        settings.DailyLimit = req.Limit;
        settings.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(await ShapeAsync(shop.Id, ct),
            req.Limit is null ? "Daily limit removed." : $"Daily limit set to R{req.Limit:N2}."));
    }

    /// <summary>Turns the password check for large withdrawals on or off. Off needs the password.</summary>
    [HttpPut("large-withdrawal-check")]
    public async Task<IActionResult> SetLargeWithdrawalCheck([FromBody] WalletToggleRequest req, CancellationToken ct)
    {
        var (shop, settings, user) = await LoadAsync(ct);
        if (shop is null || user is null) return NotFound(ApiResponse.Fail("Shop not found."));
        if (!req.On && settings.PasswordForLargeWithdrawals && !PasswordMatches(user, req.Password))
            return BadRequest(ApiResponse.Fail("Enter your account password to turn this off."));
        settings.PasswordForLargeWithdrawals = req.On;
        settings.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(await ShapeAsync(shop.Id, ct),
            req.On ? $"Withdrawals of R{WalletGuard.LargeWithdrawal:N0} or more now need your password." : "Password check turned off."));
    }

    /// <summary>Wallet alerts on the phone: the "Payments and wallet" kind of notification.</summary>
    [HttpPut("alerts")]
    public async Task<IActionResult> SetAlerts([FromBody] WalletToggleRequest req, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == UserId, ct);
        var shop = await db.SpazaShops.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        if (user is null || shop is null) return NotFound(ApiResponse.Fail("Shop not found."));
        var muted = NotificationCategories.Parse(user.MutedNotificationTypes);
        if (req.On) muted.Remove(PaymentsCategory); else muted.Add(PaymentsCategory);
        user.MutedNotificationTypes = NotificationCategories.Format(muted);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(await ShapeAsync(shop.Id, ct),
            req.On ? "Wallet alerts are on." : "Wallet alerts are off. They still appear in your notifications."));
    }

    private const string PaymentsCategory = "payments";

    private async Task<object> ShapeAsync(Guid shopId, CancellationToken ct)
    {
        var settings = await WalletGuard.LoadAsync(db, shopId, ct);
        var muted = await db.Users.Where(u => u.Id == UserId).Select(u => u.MutedNotificationTypes).FirstOrDefaultAsync(ct);
        var billing = await db.BillingProfiles.AsNoTracking().FirstOrDefaultAsync(b => b.UserId == UserId, ct);
        var now = DateTime.UtcNow;
        return new
        {
            PinSet = settings?.PinHash is not null,
            PinLockedUntil = settings?.PinLockedUntil is { } until && until > now ? until : (DateTime?)null,
            DailyLimit = settings?.DailyLimit,
            SpentToday = await WalletGuard.SpentTodayAsync(db, shopId, now, ct),
            PasswordForLargeWithdrawals = settings?.PasswordForLargeWithdrawals ?? false,
            LargeWithdrawal = WalletGuard.LargeWithdrawal,
            AlertsOn = !NotificationCategories.Parse(muted).Contains(PaymentsCategory),
            LinkedBank = billing?.AccountNumber is { Length: > 0 } number
                ? new
                {
                    billing.BankName,
                    billing.AccountHolder,
                    AccountNumberEnding = number.Length > 4 ? number[^4..] : number,
                    billing.BranchCode,
                    billing.AccountType,
                }
                : null,
        };
    }

    private async Task<(SpazaShop? Shop, ShopWalletSettings Settings, User? User)> LoadAsync(CancellationToken ct)
    {
        var shop = await db.SpazaShops.FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == UserId, ct);
        if (shop is null) return (null, new ShopWalletSettings(), user);
        var settings = await WalletGuard.LoadAsync(db, shop.Id, ct);
        if (settings is null)
        {
            settings = new ShopWalletSettings { ShopId = shop.Id };
            db.ShopWalletSettings.Add(settings);
        }
        return (shop, settings, user);
    }

    internal static bool PasswordMatches(User user, string? password)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(user.PasswordHash)) return false;
        try { return BCrypt.Net.BCrypt.Verify(password, user.PasswordHash); }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }
}

public record WalletPinRequest(string? NewPin, string? CurrentPin, string? Password);
public record WalletPasswordRequest(string? Password);
public record WalletDailyLimitRequest(decimal? Limit, string? Pin);
public record WalletToggleRequest(bool On, string? Password);
