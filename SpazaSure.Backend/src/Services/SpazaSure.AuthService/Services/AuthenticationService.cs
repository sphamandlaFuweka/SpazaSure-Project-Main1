using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SpazaSure.AuthService.DTOs;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.AuthService.Services;

public class AuthenticationService(
    SpazaSureDbContext db,
    IConfiguration config,
    IEmailSender? emailSender = null,
    ILogger<AuthenticationService>? logger = null)
{
    private readonly string _jwtSecret = config["Jwt:Secret"]!;
    private readonly int _accessExpiry = int.Parse(config["Jwt:AccessExpiryMinutes"] ?? "60");
    private readonly int _refreshExpiry = int.Parse(config["Jwt:RefreshExpiryDays"] ?? "30");

    /// <summary>Account types anyone may sign up for. Everything else (admin staff) is created by a master admin.</summary>
    private static readonly HashSet<string> PublicRoles = ["supplier", "spaza_owner", "customer"];

    /// <summary>
    /// Signs the account up. A supplier's sign-up is a request to join: it gets no session
    /// (Data is null) and can't sign in until an admin approves it.
    /// </summary>
    public async Task<(bool Success, string? Error, AuthResponse? Data)> RegisterAsync(RegisterRequest req, string ipAddress)
    {
        var addressError = AddressValidation.ValidateCoordinates(req.Latitude, req.Longitude);
        if (addressError is not null) return (false, addressError, null);
        if (!req.AcceptedPrivacyNotice) return (false, PrivacyNotice.NotAcceptedMessage, null);

        var email = req.Email?.Trim();
        var phone = req.Phone?.Trim();
        if (!string.IsNullOrEmpty(phone) && SaValidation.NormalizePhone(phone) is null)
            return (false, "Enter a valid South African phone number, e.g. 082 123 4567.", null);

        if (await db.Users.AnyAsync(u =>
            (email != null && u.Email != null && u.Email.ToLower() == email.ToLower()) ||
            (phone != null && u.Phone == phone)))
            return (false, "Email or phone already registered.", null);

        // Admin console accounts are only created by a master admin (Team page), never by self sign-up.
        if (!PublicRoles.Contains(req.Role))
            return (false, "That account type can't be registered here.", null);

        // Look up role by name from DB — no hardcoding
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == req.Role && r.IsActive);
        if (role is null)
            return (false, $"Role '{req.Role}' does not exist.", null);

        var user = new User
        {
            Email = email,
            Phone = phone,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password),
            RoleId = role.Id,
            Status = "pending"
        };
        db.Users.Add(user);
        Consents.Record(db, user.Id, Consents.PrivacyNotice, ipAddress);

        if (role.Name == "supplier")
        {
            db.Suppliers.Add(new Supplier
            {
                // Hidden from shops until an admin approves the request to join (and, with
                // manual approval on, verifies the business)
                Status = "pending",
                UserId = user.Id,
                CompanyName = req.CompanyName ?? string.Empty,
                ContactPerson = req.ContactPerson ?? string.Empty,
                Phone = phone ?? string.Empty,
                Email = email ?? string.Empty,
                Address = req.Address,
                City = req.City,
                Province = req.Province,
                PostalCode = req.PostalCode,
                Latitude = req.Latitude,
                Longitude = req.Longitude
            });
        }
        else if (role.Name == "spaza_owner")
        {
            db.SpazaShops.Add(new SpazaShop
            {
                UserId = user.Id,
                ShopName = req.ShopName ?? string.Empty,
                OwnerName = req.OwnerName ?? string.Empty,
                Phone = req.Phone ?? string.Empty,
                Address = req.Address ?? string.Empty,
                City = req.City,
                Province = req.Province,
                PostalCode = req.PostalCode,
                Latitude = req.Latitude,
                Longitude = req.Longitude
            });
        }

        await db.SaveChangesAsync();
        if (role.Name == "supplier") return (true, null, null);
        return (true, null, await IssueTokensAsync(user, role, ipAddress));
    }

    /// <summary>Refused sign-in while a supplier's request to join waits for an admin.</summary>
    public const string AccessPendingMessage =
        "Thanks for your request to join SpazaSure. We're reviewing it and will email you once you can sign in.";

    public const string AccessDeclinedMessage =
        "Your request to join SpazaSure wasn't approved. Please contact SpazaSure support if you think this is a mistake.";

    /// <summary>Why a supplier can't use the portal yet (request not approved), or null.</summary>
    private async Task<string?> SupplierAccessBlockAsync(User user)
    {
        var supplier = await db.Suppliers
            .Where(s => s.UserId == user.Id)
            .Select(s => new { s.AccessApprovedAt, s.Status })
            .FirstOrDefaultAsync();
        if (supplier is null || supplier.AccessApprovedAt is not null) return null;
        return supplier.Status == "declined" ? AccessDeclinedMessage : AccessPendingMessage;
    }

    /// <returns>
    /// Challenge instead of Data for admin accounts: the password was right and a sign-in code
    /// was emailed, to be checked by <see cref="VerifyAdminLoginCodeAsync"/>.
    /// </returns>
    public async Task<(bool Success, string? Error, AuthResponse? Data, LoginCodeChallenge? Challenge)> LoginAsync(LoginRequest req, string ipAddress)
    {
        var email = req.Email?.Trim();
        var phone = req.Phone?.Trim();
        var user = await db.Users
            .Include(u => u.Role)
                .ThenInclude(r => r.RolePermissions)
                    .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(u =>
                (email != null && u.Email != null && u.Email.ToLower() == email.ToLower()) ||
                (phone != null && u.Phone == phone));

        // A locked account is refused before the password is checked: otherwise guesses could go
        // on during the lock, and the right one would be revealed by a different message
        if (user is not null && user.LockedUntil > DateTime.UtcNow)
            return (false, LockedMessage, null, null);

        if (user is null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
        {
            if (user is not null)
            {
                user.FailedAttempts++;
                if (user.FailedAttempts >= 5)
                {
                    user.LockedUntil = DateTime.UtcNow.AddMinutes(15);
                    user.FailedAttempts = 0;
                }
                await db.SaveChangesAsync();
            }
            return (false, "Invalid credentials.", null, null);
        }

        // The admin console and supplier portal are separate apps: an account only signs in to its own.
        // The same generic error is returned so neither portal reveals what kind of account it is.
        var adminPortal = string.Equals(req.Role, "admin", StringComparison.OrdinalIgnoreCase);
        var isAdminAccount = string.Equals(user.Role.Name, "admin", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(req.Role) && adminPortal != isAdminAccount)
            return (false, "Invalid credentials.", null, null);

        // Checked only after the password matches, so suspension isn't revealed to guessers
        if (await IsSuspendedAsync(user))
            return (false, SuspendedMessage, null, null);

        // A supplier who signed up can't sign in until an admin approves the request to join
        if (await SupplierAccessBlockAsync(user) is { } accessBlock)
            return (false, accessBlock, null, null);

        // Admin accounts confirm a code emailed to them as well as the password
        if (isAdminAccount && await SendAdminLoginCodeAsync(user, ipAddress) is { } challenge)
        {
            user.FailedAttempts = 0;
            await db.SaveChangesAsync();
            return (true, null, null, challenge);
        }

        user.FailedAttempts = 0;
        user.LastLoginAt = DateTime.UtcNow;
        user.LastSeenAt = user.LastLoginAt;
        db.AuthAuditLogs.Add(new AuthAuditLog { UserId = user.Id, Event = "login", IpAddress = ipAddress });
        await db.SaveChangesAsync();

        return (true, null, await IssueTokensAsync(user, user.Role, ipAddress), null);
    }

    public async Task<(bool Success, string? Error, AuthResponse? Data)> RefreshAsync(string rawToken, string ipAddress)
    {
        var hash = JwtHelper.HashToken(rawToken);
        var stored = await db.RefreshTokens
            .Include(r => r.User)
                .ThenInclude(u => u.Role)
                    .ThenInclude(r => r.RolePermissions)
                        .ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(r => r.TokenHash == hash);

        if (stored is null || stored.IsExpired)
            return (false, "Invalid or expired refresh token.", null);

        if (stored.IsRevoked)
        {
            // A rotated-out token being replayed means it was copied: whoever holds the newer
            // token may be an attacker. End every session so the real user has to sign in again.
            // A short grace window covers the app firing two refreshes at once.
            if (stored.RevokedAt < DateTime.UtcNow.AddSeconds(-60))
            {
                var active = await db.RefreshTokens
                    .Where(r => r.UserId == stored.UserId && r.RevokedAt == null)
                    .ToListAsync();
                foreach (var t in active) t.RevokedAt = DateTime.UtcNow;
                db.AuthAuditLogs.Add(new AuthAuditLog { UserId = stored.UserId, Event = "refresh_token_reuse" });
                await db.SaveChangesAsync();
                logger?.LogWarning("Refresh token reuse detected for user {UserId}; all sessions revoked", stored.UserId);
            }
            return (false, "Invalid or expired refresh token.", null);
        }

        stored.RevokedAt = DateTime.UtcNow;
        // The apps refresh every half hour while open, so this is the "still using it" signal
        stored.User.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        // A suspended account can't keep its session alive by refreshing
        if (await IsSuspendedAsync(stored.User))
            return (false, SuspendedMessage, null);
        if (await SupplierAccessBlockAsync(stored.User) is { } accessBlock)
            return (false, accessBlock, null);

        return (true, null, await IssueTokensAsync(stored.User, stored.User.Role, ipAddress));
    }

    public async Task RevokeAsync(string rawToken)
    {
        var hash = JwtHelper.HashToken(rawToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == hash);
        if (stored is not null)
        {
            stored.RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    /// <summary>Shown while an account is locked after too many wrong passwords.</summary>
    public const string LockedMessage = "Too many wrong passwords. Try again in 15 minutes, or reset your password.";

    public const string SuspendedMessage = "This account has been suspended. Please contact SpazaSure support.";

    /// <summary>
    /// Admins suspend the supplier or spaza shop record (not the login), so check both,
    /// plus the user's own status.
    /// </summary>
    private async Task<bool> IsSuspendedAsync(User user) =>
        user.Status == "suspended" ||
        await db.Suppliers.AnyAsync(s => s.UserId == user.Id && s.Status == "suspended") ||
        await db.SpazaShops.AnyAsync(s => s.UserId == user.Id && s.Status == "suspended");

    //  ADMIN SIGN-IN CODE

    private const string AdminLoginPurpose = "admin_login";
    private const int AdminCodeMinutes = 10;
    private const int AdminCodeMaxTries = 5;
    public const string InvalidCodeMessage = "That code is wrong or has expired. Sign in again to get a new code.";

    /// <summary>
    /// Emails a 6-digit code to an admin whose password was right. Returns null (no code step)
    /// only when email isn't set up on the server, so admins are never locked out by it.
    /// </summary>
    private async Task<LoginCodeChallenge?> SendAdminLoginCodeAsync(User user, string ipAddress)
    {
        if (emailSender is null || !emailSender.IsConfigured || string.IsNullOrWhiteSpace(user.Email))
        {
            logger?.LogError("Admin {UserId} signed in with a password only: email is not configured, so no sign-in code could be sent. Set Email__SmtpHost and Email__FromAddress.", user.Id);
            return null;
        }

        // One code at a time: signing in again replaces the previous code
        var previous = await db.OtpCodes
            .Where(o => o.UserId == user.Id && o.Purpose == AdminLoginPurpose && o.UsedAt == null)
            .ToListAsync();
        db.OtpCodes.RemoveRange(previous);

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var otp = new OtpCode
        {
            UserId = user.Id,
            Email = user.Email,
            Purpose = AdminLoginPurpose,
            ExpiresAt = DateTime.UtcNow.AddMinutes(AdminCodeMinutes),
        };
        otp.Code = HashLoginCode(otp.Id, code);
        db.OtpCodes.Add(otp);
        await db.SaveChangesAsync();

        var safeIp = WebUtility.HtmlEncode(ipAddress);
        var html = $"""
            <div style="font-family:Nunito,Arial,sans-serif;background:#F5F7FF;padding:32px 16px">
              <div style="max-width:520px;margin:0 auto;background:#ffffff;border-radius:24px;overflow:hidden;border:1px solid #E8ECF8">
                <div style="background:#25449A;padding:28px 32px">
                  <div style="color:#ffffff;font-size:22px;font-weight:900">SpazaSure Admin</div>
                </div>
                <div style="padding:32px">
                  <h1 style="margin:0 0 12px;font-size:22px;color:#17244F">Your sign-in code</h1>
                  <div style="font-size:34px;font-weight:900;letter-spacing:8px;color:#25449A;margin:0 0 20px">{code}</div>
                  <p style="margin:0 0 12px;color:#5A5A7A;font-size:15px;line-height:1.6">
                    Enter this code in the admin console within {AdminCodeMinutes} minutes to finish signing in.
                  </p>
                  <p style="margin:0;color:#8888AA;font-size:13px;line-height:1.6">
                    Requested from IP address {safeIp}. If this wasn't you, someone knows your
                    password: change it now and tell the SpazaSure team.
                  </p>
                </div>
              </div>
            </div>
            """;
        var text = $"""
            Your SpazaSure admin sign-in code: {code}

            Enter it within {AdminCodeMinutes} minutes to finish signing in.
            Requested from IP address {ipAddress}. If this wasn't you, change your password now.
            """;
        try
        {
            await emailSender.SendAsync(user.Email, $"SpazaSure admin sign-in code: {code}", html, text);
        }
        catch (Exception ex)
        {
            // The code step still applies: the admin signs in again to get a new code
            logger?.LogError(ex, "Failed to send the admin sign-in code to {Email}", LogMask.Email(user.Email));
        }
        return new LoginCodeChallenge(otp.Id, LogMask.Email(user.Email));
    }

    private static string HashLoginCode(Guid challengeId, string code) =>
        JwtHelper.HashToken($"{challengeId}:{code}");

    /// <summary>Second step of an admin sign-in: the code from the email.</summary>
    public async Task<(bool Success, string? Error, AuthResponse? Data)> VerifyAdminLoginCodeAsync(
        Guid challengeId, string code, string ipAddress)
    {
        var otp = await db.OtpCodes.FirstOrDefaultAsync(o => o.Id == challengeId && o.Purpose == AdminLoginPurpose);
        if (otp?.UserId is null || otp.UsedAt is not null || otp.ExpiresAt <= DateTime.UtcNow
            || otp.FailedAttempts >= AdminCodeMaxTries)
            return (false, InvalidCodeMessage, null);

        var expected = System.Text.Encoding.UTF8.GetBytes(otp.Code);
        var given = System.Text.Encoding.UTF8.GetBytes(HashLoginCode(otp.Id, (code ?? "").Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expected, given))
        {
            otp.FailedAttempts++;
            await db.SaveChangesAsync();
            return (false, otp.FailedAttempts >= AdminCodeMaxTries
                ? "Too many wrong codes. Sign in again to get a new code."
                : "That code is wrong. Check the email and try again.", null);
        }

        otp.UsedAt = DateTime.UtcNow;
        var user = await db.Users
            .Include(u => u.Role)
                .ThenInclude(r => r.RolePermissions)
                    .ThenInclude(rp => rp.Permission)
            .FirstAsync(u => u.Id == otp.UserId);
        if (user.LockedUntil > DateTime.UtcNow) return (false, LockedMessage, null);
        if (await IsSuspendedAsync(user)) return (false, SuspendedMessage, null);

        user.LastLoginAt = DateTime.UtcNow;
        user.LastSeenAt = user.LastLoginAt;
        db.AuthAuditLogs.Add(new AuthAuditLog { UserId = user.Id, Event = "login", IpAddress = ipAddress });
        await db.SaveChangesAsync();
        return (true, null, await IssueTokensAsync(user, user.Role, ipAddress));
    }

    public async Task<bool> ForgotPasswordAsync(string email)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null) return true;

        var existing = await db.OtpCodes
            .Where(o => o.UserId == user.Id && o.Purpose == "password_reset" && o.UsedAt == null)
            .ToListAsync();
        db.OtpCodes.RemoveRange(existing);

        var rawToken = JwtHelper.GenerateRefreshToken();
        db.OtpCodes.Add(new OtpCode
        {
            UserId = user.Id,
            Email = email,
            Code = JwtHelper.HashToken(rawToken),
            Purpose = "password_reset",
            ExpiresAt = DateTime.UtcNow.AddMinutes(30)
        });

        await db.SaveChangesAsync();
        await SendPasswordResetEmailAsync(user.Email ?? email, rawToken);
        return true;
    }

    /// <summary>
    /// Emails a one-click reset link. Never throws: the caller always gets the same
    /// response whether or not the account exists, so failures are only logged.
    /// The raw token is never logged unless Email:LogResetTokens is enabled (local dev only).
    /// </summary>
    private async Task SendPasswordResetEmailAsync(string email, string rawToken)
    {
        var portalUrl = (config["Email:PortalUrl"] ?? "https://portal.spazasure.co.za").TrimEnd('/');
        var link = $"{portalUrl}/forgot-password?email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(rawToken)}";

        if (bool.TryParse(config["Email:LogResetTokens"], out var logTokens) && logTokens)
            logger?.LogInformation("[DEV] Password reset link for {Email}: {Link}", email, link);

        if (emailSender is null || !emailSender.IsConfigured)
        {
            logger?.LogWarning("Password reset requested for {Email} but email is not configured (set Email__SmtpHost and Email__FromAddress).", LogMask.Email(email));
            return;
        }

        var safeLink = WebUtility.HtmlEncode(link);
        var html = $"""
            <div style="font-family:Nunito,Arial,sans-serif;background:#F5F7FF;padding:32px 16px">
              <div style="max-width:520px;margin:0 auto;background:#ffffff;border-radius:24px;overflow:hidden;border:1px solid #E8ECF8">
                <div style="background:#25449A;padding:28px 32px">
                  <div style="color:#ffffff;font-size:22px;font-weight:900">SpazaSure</div>
                </div>
                <div style="padding:32px">
                  <h1 style="margin:0 0 12px;font-size:22px;color:#17244F">Reset your password</h1>
                  <p style="margin:0 0 24px;color:#5A5A7A;font-size:15px;line-height:1.6">
                    We received a request to reset the password for your SpazaSure account.
                    This link is valid for 30 minutes and can be used once.
                  </p>
                  <a href="{safeLink}" style="display:inline-block;background:#F8B217;color:#25449A;font-weight:800;font-size:15px;text-decoration:none;padding:14px 28px;border-radius:50px">Choose a new password</a>
                  <p style="margin:24px 0 0;color:#8888AA;font-size:13px;line-height:1.6">
                    If you didn't ask for this, you can ignore this email. Your password won't change.
                  </p>
                </div>
              </div>
            </div>
            """;
        var text = $"""
            Reset your SpazaSure password

            Open this link within 30 minutes to choose a new password:
            {link}

            If you didn't ask for this, you can ignore this email.
            """;

        try
        {
            await emailSender.SendAsync(email, "Reset your SpazaSure password", html, text);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to send password reset email to {Email}", LogMask.Email(email));
        }
    }

    public async Task<(bool Success, string? Error)> ResetPasswordAsync(ResetPasswordRequest req)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == req.Email);
        if (user is null) return (false, "Invalid or expired reset token.");

        var otp = await db.OtpCodes.FirstOrDefaultAsync(o =>
            o.UserId == user.Id &&
            o.Code == JwtHelper.HashToken(req.Token) &&
            o.Purpose == "password_reset" &&
            o.UsedAt == null &&
            o.ExpiresAt > DateTime.UtcNow);

        if (otp is null) return (false, "Invalid or expired reset token.");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.FailedAttempts = 0;
        user.LockedUntil = null;
        otp.UsedAt = DateTime.UtcNow;

        var tokens = await db.RefreshTokens
            .Where(r => r.UserId == user.Id && r.RevokedAt == null)
            .ToListAsync();
        foreach (var t in tokens) t.RevokedAt = DateTime.UtcNow;

        db.AuthAuditLogs.Add(new AuthAuditLog { UserId = user.Id, Event = "password_reset" });
        await db.SaveChangesAsync();
        return (true, null);
    }

    private async Task<AuthResponse> IssueTokensAsync(User user, Role role, string ipAddress)
    {
        // Load permissions if not already loaded
        var permissions = role.RolePermissions.Any()
            ? role.RolePermissions.Select(rp => rp.Permission.Name).ToList()
            : await db.RolePermissions
                .Where(rp => rp.RoleId == role.Id)
                .Select(rp => rp.Permission.Name)
                .ToListAsync();

        var accessToken = JwtHelper.GenerateAccessToken(
            user.Id.ToString(), role.Name, permissions, _jwtSecret, _accessExpiry);

        var rawRefresh = JwtHelper.GenerateRefreshToken();
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = JwtHelper.HashToken(rawRefresh),
            IpAddress = ipAddress,
            ExpiresAt = DateTime.UtcNow.AddDays(_refreshExpiry)
        });
        await db.SaveChangesAsync();

        return new AuthResponse(
            accessToken,
            rawRefresh,
            DateTime.UtcNow.AddMinutes(_accessExpiry),
            role.Name,
            user.Id
        );
    }
}
