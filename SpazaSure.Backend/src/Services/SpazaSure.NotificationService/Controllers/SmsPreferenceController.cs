using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.NotificationService.Services;
using SpazaSure.Shared.Models;

namespace SpazaSure.NotificationService.Controllers;

public record SmsPreferenceRequest(bool Enabled);

/// <summary>
/// The app's "SMS updates" switch: texts about orders, payouts and the account, sent when a phone
/// push can't reach the person. On unless they switch it off. (News and offers by SMS is a separate
/// marketing choice, kept with the shopper or shop profile.)
/// </summary>
[ApiController]
[Route("api/shop/notifications/sms")]
[Authorize]
public class SmsPreferenceController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!Guid.TryParse(NotificationUser.Get(User), out var userId)) return Unauthorized();
        var offAt = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.SmsUpdatesOffAt).FirstOrDefaultAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { enabled = offAt is null }));
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SmsPreferenceRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(NotificationUser.Get(User), out var userId)) return Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return NotFound(ApiResponse.Fail("Account not found."));
        user.SmsUpdatesOffAt = req.Enabled ? null : user.SmsUpdatesOffAt ?? DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { enabled = req.Enabled },
            req.Enabled ? "SMS updates are on." : "SMS updates are off. You'll still see updates in the app."));
    }
}
