using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Models;

namespace SpazaSure.NotificationService.Controllers;

public record NotificationPreferencesRequest(List<string>? Muted);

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
        var muted = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => u.MutedNotificationTypes).FirstOrDefaultAsync(ct);
        return Ok(ApiResponse<object>.Ok(Shape(muted)));
    }

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] NotificationPreferencesRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(NotificationUser.Get(User), out var userId)) return Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return NotFound(ApiResponse.Fail("Account not found."));
        user.MutedNotificationTypes = NotificationCategories.Format(req.Muted);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(Shape(user.MutedNotificationTypes), "Notification choices saved."));
    }

    private static object Shape(string? mutedSetting)
    {
        var muted = NotificationCategories.Parse(mutedSetting);
        return new
        {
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
