using Microsoft.AspNetCore.Mvc;
using SpazaSure.AuthService.DTOs;
using SpazaSure.AuthService.Services;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;

namespace SpazaSure.AuthService.Controllers;

[ApiController]
[Route("api/supplier/auth")]
public class AuthController(AuthenticationService authService, SpazaSureDbContext db, EventPublisher events) : ControllerBase
{
    private string IpAddress => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>
    /// A supplier's request to join. No session is given: an admin approves the request first
    /// (Suppliers page), and only then can the supplier sign in. Shops and shoppers sign up in
    /// the app through their own endpoints.
    /// </summary>
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest req)
    {
        if (!string.Equals(req.Role, "supplier", StringComparison.OrdinalIgnoreCase))
            return BadRequest(ApiResponse.Fail("That account type can't be registered here."));

        var (success, error, _) = await authService.RegisterAsync(req with { Role = "supplier" }, IpAddress);
        if (!success) return BadRequest(ApiResponse.Fail(error!));

        await AdminAlerts.NotifyAdminsAsync(db, events, "account", "New supplier request to join",
            $"{req.CompanyName ?? req.Email ?? "A supplier"} asked to join SpazaSure. Approve or decline it on the Suppliers page.");
        return Ok(ApiResponse.Ok(AuthenticationService.AccessPendingMessage));
    }

    /// <summary>Signs in. Admin accounts get a code by email first (requiresCode), then call login/verify-code.</summary>
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest req)
    {
        var (success, error, data, challenge) = await authService.LoginAsync(req, IpAddress);
        if (!success) return Unauthorized(ApiResponse.Fail(error!));
        if (challenge is not null)
            return Ok(ApiResponse<object>.Ok(
                new { requiresCode = true, challengeId = challenge.ChallengeId, email = challenge.Email },
                $"We've emailed a sign-in code to {challenge.Email}."));
        return Ok(ApiResponse<AuthResponse>.Ok(data!));
    }

    [HttpPost("login/verify-code")]
    public async Task<IActionResult> VerifyLoginCode(VerifyLoginCodeRequest req)
    {
        var (success, error, data) = await authService.VerifyAdminLoginCodeAsync(req.ChallengeId, req.Code, IpAddress);
        if (!success) return Unauthorized(ApiResponse.Fail(error!));
        return Ok(ApiResponse<AuthResponse>.Ok(data!));
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(RefreshRequest req)
    {
        var (success, error, data) = await authService.RefreshAsync(req.RefreshToken, IpAddress);
        if (!success) return Unauthorized(ApiResponse.Fail(error!));
        return Ok(ApiResponse<AuthResponse>.Ok(data!));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest req)
    {
        await authService.RevokeAsync(req.RefreshToken);
        return Ok(ApiResponse.Ok("Logged out."));
    }

    // Always returns 200 to prevent email enumeration
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest req)
    {
        await authService.ForgotPasswordAsync(req.Email);
        return Ok(ApiResponse.Ok("If that email exists, a reset link has been sent."));
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest req)
    {
        var (success, error) = await authService.ResetPasswordAsync(req);
        if (!success) return BadRequest(ApiResponse.Fail(error!));
        return Ok(ApiResponse.Ok("Password reset successfully. Please sign in."));
    }
}
