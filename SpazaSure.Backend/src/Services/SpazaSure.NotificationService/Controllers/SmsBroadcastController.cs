using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.NotificationService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;

namespace SpazaSure.NotificationService.Controllers;

/// <param name="WaitlistIds">Specific waitlist people an admin ticked; used instead of the audiences.</param>
public record SmsBroadcastRequest(List<string>? Audiences, string? Message, List<Guid>? WaitlistIds = null);

/// <summary>Admin announcement SMS to people who agreed to marketing.</summary>
[ApiController]
[Route("api/admin/sms-broadcast")]
[Authorize(Roles = "admin")]
public class SmsBroadcastController(SpazaSureDbContext db, SmsBroadcast broadcast) : ControllerBase
{
    /// <summary>How many people would get it, the final text, and the last broadcast's progress.</summary>
    [HttpGet]
    public async Task<IActionResult> Preview([FromQuery] string? audiences, [FromQuery] string? message,
        [FromQuery] string? waitlistIds, CancellationToken ct)
    {
        var groups = Groups(audiences?.Split(','));
        var recipients = await SmsBroadcast.RecipientsAsync(db, groups, Ids(waitlistIds?.Split(',')), ct);
        var text = string.IsNullOrWhiteSpace(message) ? null : broadcast.ComposeText(message);
        return Ok(ApiResponse<object>.Ok(new
        {
            configured = broadcast.Configured,
            recipients = recipients.Count,
            byAudience = recipients.GroupBy(r => r.Audience).ToDictionary(g => g.Key, g => g.Count()),
            text,
            characters = text?.Length ?? 0,
            maxCharacters = SmsNotifier.MaxLength,
            last = broadcast.Last,
        }));
    }

    /// <summary>The same preview for ticked waitlist people (too many ids for a web address).</summary>
    [HttpPost("preview")]
    public Task<IActionResult> PreviewPicked([FromBody] SmsBroadcastRequest req, CancellationToken ct) =>
        Preview(string.Join(',', req.Audiences ?? []), req.Message,
            string.Join(',', req.WaitlistIds?.Select(g => g.ToString()) ?? []), ct);

    [HttpPost]
    public async Task<IActionResult> Send([FromBody] SmsBroadcastRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Message)) return BadRequest(ApiResponse.Fail("Write the message first."));
        var groups = Groups(req.Audiences);
        var picked = Ids(req.WaitlistIds?.Select(g => g.ToString()));
        if (groups.Count == 0 && picked is null) return BadRequest(ApiResponse.Fail("Choose at least one audience."));

        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var admin = Guid.TryParse(adminId, out var id)
            ? await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.DisplayName ?? u.Email).FirstOrDefaultAsync(ct)
            : null;
        var (queued, error) = await broadcast.StartAsync(groups, req.Message, admin ?? "an admin", ct, picked);
        if (error is not null) return BadRequest(ApiResponse.Fail(error));

        db.AuthAuditLogs.Add(new SpazaSure.Infrastructure.Entities.AuthAuditLog
        {
            UserId = id, Event = $"sms_broadcast:{(picked is null ? string.Join('+', groups) : "selected")}:{queued}",
        });
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { queued }, $"Sending to {queued} people. This page shows the progress."));
    }

    /// <summary>The ticked waitlist people (at most 1,000), or null when none were picked.</summary>
    private static List<Guid>? Ids(IEnumerable<string>? raw)
    {
        var ids = (raw ?? []).Select(v => Guid.TryParse(v.Trim(), out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty).Distinct().Take(1000).ToList();
        return ids.Count == 0 ? null : ids;
    }

    private static List<string> Groups(IEnumerable<string>? requested) =>
        (requested ?? []).Select(a => a.Trim().ToLowerInvariant()).Where(SmsBroadcast.IsAudience).Distinct().ToList();
}

/// <summary>
/// Africa's Talking calls this when someone replies STOP to a bulk SMS. The URL carries a secret key
/// (Sms:OptOutKey), since Africa's Talking doesn't sign its callbacks.
/// </summary>
[ApiController]
[Route("api/sms/opt-out")]
public class SmsOptOutController(SpazaSureDbContext db, IConfiguration config, ILogger<SmsOptOutController> logger) : ControllerBase
{
    /// <summary>Phone number to remove from all SpazaSure marketing SMS lists.</summary>
    public sealed record PublicSmsOptOutRequest(string? Phone);

    [HttpPost]
    [AllowAnonymous]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> OptOut([FromQuery] string? key, [FromForm] string? phoneNumber, CancellationToken ct)
    {
        var expected = config["Sms:OptOutKey"];
        if (string.IsNullOrEmpty(expected) || key is null ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(expected)))
            return Unauthorized();

        var changed = await SmsBroadcast.OptOutAsync(db, phoneNumber, ct);
        logger.LogInformation("SMS opt-out: marketing turned off for {Accounts} account(s).", changed);
        return Ok();
    }

    [HttpPost("public")]
    [AllowAnonymous]
    [Consumes("application/json")]
    public async Task<IActionResult> PublicOptOut([FromBody] PublicSmsOptOutRequest req, CancellationToken ct)
    {
        var phone = SaValidation.NormalizePhone(req.Phone);
        if (phone is null)
            return BadRequest(ApiResponse.Fail("Enter the South African mobile number that received the SMS."));

        await SmsBroadcast.OptOutAsync(db, phone, ct);
        return Ok(ApiResponse.Ok("If this number was receiving SpazaSure marketing SMS, it has been opted out."));
    }
}
