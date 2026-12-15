using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.NotificationService.Data;
using SpazaSure.NotificationService.Services;
using SpazaSure.NotificationService.Models;

namespace SpazaSure.NotificationService.Controllers;

internal static class NotificationUser
{
    /// <summary>
    /// The signed-in user's id. JWT "sub" is mapped to ClaimTypes.NameIdentifier when the token is
    /// read, so look there first (reading only "sub" returned an empty id and an empty inbox).
    /// </summary>
    public static string Get(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? user.FindFirstValue("id") ?? "";

    public static IQueryable<Notification> Page(IQueryable<Notification> query, int page, int pageSize) =>
        query.Skip((Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 100)).Take(Math.Clamp(pageSize, 1, 100));
}

/// <summary>Notifications for the dashboard (suppliers and admins).</summary>
[ApiController]
[Route("api/supplier/notifications")]
[Authorize]
public class NotificationsController : ControllerBase
{
    private readonly NotificationDbContext _db;

    public NotificationsController(NotificationDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var query = _db.Notifications
            .Where(n => n.SupplierId == userId)
            .OrderByDescending(n => n.CreatedAt);

        var total = await query.CountAsync();
        var items = await NotificationUser.Page(query, page, pageSize).ToListAsync();

        return Ok(new { data = items, total, page, pageSize });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount()
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var count = await _db.Notifications.CountAsync(n => n.SupplierId == userId && !n.IsRead);
        return Ok(new { count });
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id)
    {
        var userId = NotificationUser.Get(User);
        var notification = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.SupplierId == userId);
        if (notification == null) return NotFound();

        notification.IsRead = true;
        await _db.SaveChangesAsync();
        return Ok(new { message = "Marked as read" });
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllAsRead()
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        await _db.Notifications
            .Where(n => n.SupplierId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
        return Ok(new { message = "All marked as read" });
    }
}

/// <summary>
/// Shop-facing notifications endpoint for the mobile app.
/// Same logic as supplier — the SupplierId field stores the user's ID regardless of role.
/// </summary>
[ApiController]
[Route("api/shop/notifications")]
[Authorize]
public class ShopNotificationsController : ControllerBase
{
    private readonly NotificationDbContext _db;

    public ShopNotificationsController(NotificationDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var query = _db.Notifications
            .Where(n => n.SupplierId == userId)
            .OrderByDescending(n => n.CreatedAt);

        var total = await query.CountAsync();
        var items = await NotificationUser.Page(query, page, pageSize)
            .Select(n => new
            {
                n.Id,
                n.Type,
                n.Title,
                n.Message,
                n.Priority,
                n.IsRead,
                n.ReferenceId,
                n.CreatedAt
            })
            .ToListAsync();

        return Ok(new { success = true, data = items, total, page, pageSize });
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount()
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var count = await _db.Notifications.CountAsync(n => n.SupplierId == userId && !n.IsRead);
        return Ok(new { success = true, data = new { count } });
    }

    [HttpPut("{id}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id)
    {
        var userId = NotificationUser.Get(User);
        var notification = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.SupplierId == userId);
        if (notification == null) return NotFound();
        notification.IsRead = true;
        await _db.SaveChangesAsync();
        return Ok(new { success = true, message = "Marked as read" });
    }

    /// <summary>One notification, for opening it from a phone notification.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetOne(Guid id)
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var n = await _db.Notifications.AsNoTracking()
            .Where(x => x.Id == id && x.SupplierId == userId)
            .Select(x => new { x.Id, x.Type, x.Title, x.Message, x.Priority, x.IsRead, x.ReferenceId, x.CreatedAt })
            .FirstOrDefaultAsync();
        return n is null ? NotFound() : Ok(new { success = true, data = n });
    }

    /// <summary>Puts a notification back to unread, to come back to it later.</summary>
    [HttpPut("{id}/unread")]
    public async Task<IActionResult> MarkAsUnread(Guid id)
    {
        var userId = NotificationUser.Get(User);
        var notification = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.SupplierId == userId);
        if (notification == null) return NotFound();
        notification.IsRead = false;
        await _db.SaveChangesAsync();
        return Ok(new { success = true, message = "Marked as unread" });
    }

    /// <summary>Removes a notification from this person's list.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var removed = await _db.Notifications
            .Where(n => n.Id == id && n.SupplierId == userId)
            .ExecuteDeleteAsync();
        return removed == 0 ? NotFound() : Ok(new { success = true, message = "Notification deleted" });
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllAsRead()
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        await _db.Notifications
            .Where(n => n.SupplierId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
        return Ok(new { success = true, message = "All marked as read" });
    }

    /// <summary>Links this phone to the signed-in account for push notifications.</summary>
    [HttpPost("devices")]
    public async Task<IActionResult> RegisterDevice([FromBody] RegisterDeviceRequest req)
    {
        var userId = NotificationUser.Get(User);
        if (userId.Length == 0) return Unauthorized();
        var token = req.Token?.Trim() ?? "";
        if (token.Length is < 20 or > 512) return BadRequest(new { success = false, message = "Invalid device token." });
        var platform = req.Platform?.Trim().ToLowerInvariant() switch
        {
            "ios" => "ios",
            // Huawei phones without Google services, registered through Huawei Push Kit
            PushSender.HuaweiPlatform => PushSender.HuaweiPlatform,
            _ => "android",
        };

        // A phone belongs to whoever signed in on it last
        var device = await _db.DeviceTokens.FirstOrDefaultAsync(d => d.Token == token);
        if (device is null)
            _db.DeviceTokens.Add(new DeviceToken { UserId = userId, Token = token, Platform = platform });
        else
        {
            device.UserId = userId;
            device.Platform = platform;
            device.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
        return Ok(new { success = true });
    }

    /// <summary>Stops push notifications to this phone (called when signing out).</summary>
    [HttpDelete("devices")]
    public async Task<IActionResult> RemoveDevice([FromQuery] string token)
    {
        var userId = NotificationUser.Get(User);
        await _db.DeviceTokens.Where(d => d.Token == token && d.UserId == userId).ExecuteDeleteAsync();
        return Ok(new { success = true });
    }
}

public record RegisterDeviceRequest(string? Token, string? Platform);
