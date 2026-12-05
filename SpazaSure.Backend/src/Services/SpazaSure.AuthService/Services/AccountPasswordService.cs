using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.AuthService.Services;

public sealed record PasswordResult(bool Success, string Message, int StatusCode = StatusCodes.Status200OK);

/// <summary>
/// Changing a password while signed in (every role), and resetting a forgotten one with a code
/// sent by SMS (shop owners and shoppers, who sign in with their phone number).
/// </summary>
public class AccountPasswordService(
    SpazaSureDbContext db, IConfiguration config, ISmsSender sms, ILogger<AccountPasswordService> logger)
{
    public const int MinLength = 8;
    private const string ResetPurpose = "phone_password_reset";
    private const string GenericSent = "If an account uses this number, a reset code has been sent.";
    private const string BadCode = "The code is wrong or has expired. Ask for a new one.";

    /// <summary>Null when the password is fine, else why not.</summary>
    public static string? WeakPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"Use at least {MinLength} characters.";
        if (password.Length > 128) return "Use at most 128 characters.";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            return "Use letters and at least one number.";
        return null;
    }

    /// <summary>
    /// Checks the current password and sets the new one. Every other signed-in device is signed
    /// out; the device that made the change keeps its session when it sends its refresh token.
    /// </summary>
    public async Task<PasswordResult> ChangeAsync(
        Guid userId, string? currentPassword, string? newPassword, string? keepRefreshToken, string? ip)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null) return new(false, "Account not found.", StatusCodes.Status404NotFound);
        if (string.IsNullOrEmpty(user.PasswordHash) || string.IsNullOrEmpty(currentPassword)
            || !BCrypt.Net.BCrypt.Verify(currentPassword, user.PasswordHash))
        {
            db.AuthAuditLogs.Add(new AuthAuditLog { UserId = user.Id, Event = "password_change_failed", IpAddress = ip });
            await db.SaveChangesAsync();
            return new(false, "Your current password isn't right.", StatusCodes.Status400BadRequest);
        }
        if (WeakPassword(newPassword) is { } weak) return new(false, weak, StatusCodes.Status400BadRequest);
        if (BCrypt.Net.BCrypt.Verify(newPassword, user.PasswordHash))
            return new(false, "Choose a password you haven't used here before.", StatusCodes.Status400BadRequest);

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        await SignOutOtherDevicesAsync(user.Id, keepRefreshToken);
        db.AuthAuditLogs.Add(new AuthAuditLog { UserId = user.Id, Event = "password_changed", IpAddress = ip });
        await db.SaveChangesAsync();
        return new(true, "Password changed. Other devices have been signed out.");
    }

    /// <summary>Sends a 6-digit reset code by SMS when an app account uses this number.</summary>
    public async Task<PasswordResult> SendResetCodeAsync(string? phone, string role, CancellationToken ct = default)
    {
        if (!HashKeyReady) return new(false, "Password reset by SMS isn't available right now. Contact SpazaSure support.", StatusCodes.Status503ServiceUnavailable);
        var normalized = SaValidation.NormalizePhone(phone);
        if (normalized is null) return new(false, "Enter a valid South African mobile number.", StatusCodes.Status400BadRequest);

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Phone == normalized && u.Status != "deleted" && u.Role.Name == role)
            .Select(u => new { u.Id })
            .FirstOrDefaultAsync(ct);
        // Same answer either way, so nobody can find out which numbers have accounts
        if (user is null) return new(true, GenericSent);

        var now = DateTime.UtcNow;
        var recent = db.OtpCodes.Where(o => o.Phone == normalized && o.Purpose == ResetPurpose && o.CreatedAt >= now.AddDays(-1));
        if (await recent.CountAsync(ct) >= 5)
            return new(false, "Too many codes asked for today. Try again tomorrow or contact support.", StatusCodes.Status429TooManyRequests);
        if (await recent.AnyAsync(o => o.CreatedAt >= now.AddSeconds(-60), ct))
            return new(false, "Wait a minute before asking for another code.", StatusCodes.Status429TooManyRequests);

        db.OtpCodes.RemoveRange(await db.OtpCodes
            .Where(o => o.Phone == normalized && o.Purpose == ResetPurpose && o.UsedAt == null).ToListAsync(ct));
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var otp = new OtpCode
        {
            UserId = user.Id, Phone = normalized, Code = Hash(normalized, code), Purpose = ResetPurpose, ExpiresAt = now.AddMinutes(10),
        };
        db.OtpCodes.Add(otp);
        await db.SaveChangesAsync(ct);

        try
        {
            await sms.SendAsync(normalized, $"Your SpazaSure password reset code is {code}. It expires in 10 minutes. Never share it.", ct);
        }
        catch (SmsDeliveryException ex)
        {
            logger.LogWarning(ex, "Could not send a password reset code.");
            db.OtpCodes.Remove(otp);
            await db.SaveChangesAsync(ct);
            return new(false, "We couldn't send the code. Please try again later or contact support.", StatusCodes.Status502BadGateway);
        }
        return new(true, GenericSent);
    }

    /// <summary>Sets a new password when the SMS code is right, and signs out every device.</summary>
    public async Task<PasswordResult> ResetWithCodeAsync(string? phone, string? code, string? newPassword, string role, string? ip)
    {
        if (!HashKeyReady) return new(false, "Password reset by SMS isn't available right now. Contact SpazaSure support.", StatusCodes.Status503ServiceUnavailable);
        var normalized = SaValidation.NormalizePhone(phone);
        if (normalized is null) return new(false, "Enter a valid South African mobile number.", StatusCodes.Status400BadRequest);
        if (WeakPassword(newPassword) is { } weak) return new(false, weak, StatusCodes.Status400BadRequest);

        var now = DateTime.UtcNow;
        var otp = await db.OtpCodes
            .Where(o => o.Phone == normalized && o.Purpose == ResetPurpose && o.UsedAt == null && o.ExpiresAt > now)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync();
        if (otp is null || otp.FailedAttempts >= 5) return new(false, BadCode, StatusCodes.Status400BadRequest);

        var candidate = code?.Trim() ?? "";
        var matches = Regex.IsMatch(candidate, @"^\d{6}$") &&
                      CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(otp.Code), Encoding.UTF8.GetBytes(Hash(normalized, candidate)));
        if (!matches)
        {
            otp.FailedAttempts++;
            if (otp.FailedAttempts >= 5) otp.UsedAt = now;
            await db.SaveChangesAsync();
            return new(false, BadCode, StatusCodes.Status400BadRequest);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == otp.UserId && u.Role.Name == role && u.Status != "deleted");
        if (user is null) return new(false, BadCode, StatusCodes.Status400BadRequest);

        otp.UsedAt = now;
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.FailedAttempts = 0;
        user.LockedUntil = null;
        await SignOutOtherDevicesAsync(user.Id, keepRefreshToken: null);
        db.AuthAuditLogs.Add(new AuthAuditLog { UserId = user.Id, Event = "password_reset_sms", IpAddress = ip });
        await db.SaveChangesAsync();
        return new(true, "Password reset. Sign in with your new password.");
    }

    private async Task SignOutOtherDevicesAsync(Guid userId, string? keepRefreshToken)
    {
        var keep = string.IsNullOrWhiteSpace(keepRefreshToken) ? null : JwtHelper.HashToken(keepRefreshToken);
        foreach (var t in await db.RefreshTokens.Where(r => r.UserId == userId && r.RevokedAt == null).ToListAsync())
            if (t.TokenHash != keep) t.RevokedAt = DateTime.UtcNow;
    }

    private string HashKey => config["PhoneVerification:HashKey"] ?? "";
    private bool HashKeyReady => HashKey.Length >= 32;

    private string Hash(string phone, string code) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(HashKey), Encoding.UTF8.GetBytes($"reset:{phone}:{code}")));
}
