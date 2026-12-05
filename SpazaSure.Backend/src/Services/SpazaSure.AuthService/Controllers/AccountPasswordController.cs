using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SpazaSure.AuthService.Services;
using SpazaSure.Shared.Models;

namespace SpazaSure.AuthService.Controllers;

public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword, string? RefreshToken);
public record SendResetCodeRequest(string? Phone);
public record ResetWithCodeRequest(string? Phone, string? Code, string? NewPassword);

/// <summary>
/// Passwords for every kind of account. Each app keeps calling its own auth path (supplier and
/// admin on /api/supplier/auth, shop owners on /api/shop/auth, shoppers on /api/customer/auth).
/// </summary>
[ApiController]
public class AccountPasswordController(AccountPasswordService passwords) : ControllerBase
{
    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    /// <summary>Change the password while signed in: needs the current one.</summary>
    [Authorize]
    [HttpPost("/api/supplier/auth/change-password")]
    [HttpPost("/api/shop/auth/change-password")]
    [HttpPost("/api/customer/auth/change-password")]
    public async Task<IActionResult> Change([FromBody] ChangePasswordRequest req)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
        return Reply(await passwords.ChangeAsync(userId, req.CurrentPassword, req.NewPassword, req.RefreshToken, Ip));
    }

    /// <summary>Forgot password, step 1: a code by SMS to the account's phone number.</summary>
    [HttpPost("/api/shop/auth/password-reset/send-code")]
    public async Task<IActionResult> ShopSendCode([FromBody] SendResetCodeRequest req, CancellationToken ct) =>
        Reply(await passwords.SendResetCodeAsync(req.Phone, "spaza_owner", ct));

    [HttpPost("/api/customer/auth/password-reset/send-code")]
    public async Task<IActionResult> CustomerSendCode([FromBody] SendResetCodeRequest req, CancellationToken ct) =>
        Reply(await passwords.SendResetCodeAsync(req.Phone, "customer", ct));

    /// <summary>Forgot password, step 2: the code and a new password.</summary>
    [HttpPost("/api/shop/auth/password-reset")]
    public async Task<IActionResult> ShopReset([FromBody] ResetWithCodeRequest req) =>
        Reply(await passwords.ResetWithCodeAsync(req.Phone, req.Code, req.NewPassword, "spaza_owner", Ip));

    [HttpPost("/api/customer/auth/password-reset")]
    public async Task<IActionResult> CustomerReset([FromBody] ResetWithCodeRequest req) =>
        Reply(await passwords.ResetWithCodeAsync(req.Phone, req.Code, req.NewPassword, "customer", Ip));

    private IActionResult Reply(PasswordResult result) =>
        result.Success
            ? Ok(ApiResponse.Ok(result.Message))
            : StatusCode(result.StatusCode, ApiResponse.Fail(result.Message));
}
