using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Models;

namespace SpazaSure.NotificationService.Controllers;

/// <param name="Muted">Kinds switched off. Null leaves them as they are.</param>
/// <param name="QuietFrom">Quiet hours start, "HH:mm" South African time; with QuietTo.</param>
/// <param name="QuietHoursOn">False switches quiet hours off; null leaves them as they are.</param>
public record NotificationPreferencesRequest(
    List<string>? Muted, bool? QuietHoursOn = null, string? QuietFrom = null, string? QuietTo = null);

/// <summary>
/// Which kinds of notification reach this person's phone (push and SMS). Saved on the account,
/// so the choice follows them to a new phone. Muted kinds still appear in the app's inbox.
/// </summary>
[ApiController]
[Route("api/shop/notifications/preferences")]
[Authorize]
public class NotificationPreferencesController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!Guid.TryParse(NotificationUser.Get(User), out var userId)) return Unauthorized();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.MutedNotificationTypes, u.QuietHours }).FirstOrDefaultAsync(ct);
        return Ok(ApiResponse<object>.Ok(Shape(user?.MutedNotificationTypes, user?.QuietHours)));
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] NotificationPreferencesRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(NotificationUser.Get(User), out var userId)) return Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return NotFound(ApiResponse.Fail("Account not found."));
        if (req.Muted is not null) user.MutedNotificationTypes = NotificationCategories.Format(req.Muted);
        if (req.QuietHoursOn == false) user.QuietHours = null;
        else if (req.QuietHoursOn == true)
        {
            var quiet = NotificationCategories.FormatQuietHours(req.QuietFrom, req.QuietTo);
            if (quiet is null)
                return BadRequest(ApiResponse.Fail("Choose a start and an end time for quiet hours, e.g. 21:00 to 06:00."));
            user.QuietHours = quiet;
        }
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(Shape(user.MutedNotificationTypes, user.QuietHours), "Notification choices saved."));
    }

    private static object Shape(string? mutedSetting, string? quietHours)
    {
        var muted = NotificationCategories.Parse(mutedSetting);
        var quiet = NotificationCategories.ParseQuietHours(quietHours);
        return new
        {
            quietHours = quiet is { } q
                ? new { on = true, from = q.From.ToString("HH:mm"), to = q.To.ToString("HH:mm") }
                : new { on = false, from = "21:00", to = "06:00" },
            categories = NotificationCategories.All.Select(c => new
            {
                c.Key,
                c.Label,
                c.Description,
                c.CanMute,
                // The notification types in this kind, so the app can quiet its own pop-ups too
                c.Types,
                on = !c.CanMute || !muted.Contains(c.Key),
            }),
        };
    }
}
