using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.NotificationService.Services;
using SpazaSure.Shared.Models;

namespace SpazaSure.NotificationService.Controllers;

/// <param name="Channel">"sms" or "email".</param>
/// <param name="To">Phone numbers or email addresses; an entry may hold several separated by commas or new lines.</param>
/// <param name="Subject">Email only.</param>
public record DirectMessageRequest(string? Channel, List<string>? To, string? Subject, string? Message);

/// <summary>An admin's own SMS or email to particular people (see <see cref="DirectMessenger"/>).</summary>
[ApiController]
[Route("api/admin/direct-messages")]
[Authorize(Roles = "admin")]
public class DirectMessageController(SpazaSureDbContext db, DirectMessenger messenger) : ControllerBase
{
    /// <summary>Whether SMS and email can be sent, and the limits.</summary>
    [HttpGet]
    public IActionResult Status() => Ok(ApiResponse<object>.Ok(new
    {
        smsConfigured = messenger.SmsConfigured,
        emailConfigured = messenger.EmailConfigured,
        maxRecipients = DirectMessenger.MaxRecipients,
        maxSmsCharacters = SmsNotifier.MaxLength,
        maxEmailCharacters = DirectMessenger.MaxEmailLength,
    }));

    /// <summary>Accounts to pick from, by name, shop, company, phone or email.</summary>
    [HttpGet("people")]
    public async Task<IActionResult> People([FromQuery] string? q, CancellationToken ct) =>
        Ok(ApiResponse<List<DirectPerson>>.Ok(await messenger.SearchAsync(q, ct)));

    /// <summary>Who will get it, which entries aren't valid, and the message as the first person will see it.</summary>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] DirectMessageRequest req, CancellationToken ct)
    {
        var channel = req.Channel?.Trim().ToLowerInvariant();
        if (!DirectMessenger.IsChannel(channel)) return BadRequest(ApiResponse.Fail("Choose SMS or email."));
        var (valid, invalid) = DirectMessenger.Parse(channel!, req.To);
        var recipients = await messenger.IdentifyAsync(channel!, valid.Take(DirectMessenger.MaxRecipients + 1).ToList(), ct);
        var first = recipients.FirstOrDefault();
        var message = req.Message ?? "";

        object? sample = null;
        if (!string.IsNullOrWhiteSpace(message))
        {
            if (channel == DirectMessenger.Sms)
            {
                var text = DirectMessenger.ComposeSms(message, first?.Name);
                sample = new { text, characters = text.Length };
            }
            else
            {
                var mail = DirectMessenger.ComposeEmail(req.Subject ?? "", message, first?.Name);
                sample = new { subject = mail.Subject, html = mail.Html };
            }
        }

        return Ok(ApiResponse<object>.Ok(new
        {
            recipients = recipients.Take(DirectMessenger.MaxRecipients),
            total = valid.Count,
            tooMany = valid.Count > DirectMessenger.MaxRecipients,
            invalid,
            sample,
        }));
    }

    [HttpPost]
    public async Task<IActionResult> Send([FromBody] DirectMessageRequest req, CancellationToken ct)
    {
        var channel = req.Channel?.Trim().ToLowerInvariant();
        if (!DirectMessenger.IsChannel(channel)) return BadRequest(ApiResponse.Fail("Choose SMS or email."));
        var sms = channel == DirectMessenger.Sms;
        if (sms && !messenger.SmsConfigured) return BadRequest(ApiResponse.Fail("SMS isn't set up on the server."));
        if (!sms && !messenger.EmailConfigured) return BadRequest(ApiResponse.Fail("Email isn't set up on the server."));

        var message = req.Message?.Trim() ?? "";
        if (message.Length == 0) return BadRequest(ApiResponse.Fail("Write the message first."));
        if (!sms && string.IsNullOrWhiteSpace(req.Subject)) return BadRequest(ApiResponse.Fail("Add a subject for the email."));
        if (!sms && req.Subject!.Length > DirectMessenger.MaxSubjectLength)
            return BadRequest(ApiResponse.Fail($"Keep the subject to {DirectMessenger.MaxSubjectLength} characters."));
        if (!sms && message.Length > DirectMessenger.MaxEmailLength)
            return BadRequest(ApiResponse.Fail($"Keep the email to {DirectMessenger.MaxEmailLength} characters."));

        var (valid, invalid) = DirectMessenger.Parse(channel!, req.To);
        if (invalid.Count > 0)
            return BadRequest(ApiResponse.Fail($"Fix or remove these first: {string.Join(", ", invalid.Take(5))}"));
        if (valid.Count == 0)
            return BadRequest(ApiResponse.Fail(sms ? "Add at least one phone number." : "Add at least one email address."));
        if (valid.Count > DirectMessenger.MaxRecipients)
            return BadRequest(ApiResponse.Fail(
                $"That's {valid.Count} people. Send to at most {DirectMessenger.MaxRecipients} at a time; for announcements to whole groups use SMS Announcements."));

        if (sms && DirectMessenger.ComposeSms(message, null).Length > SmsNotifier.MaxLength)
            return BadRequest(ApiResponse.Fail($"Shorten the SMS to {SmsNotifier.MaxLength} characters."));

        var recipients = await messenger.IdentifyAsync(channel!, valid, ct);
        var results = await messenger.SendAsync(channel!, recipients, req.Subject, message, ct);
        var sent = results.Count(r => r.Sent);

        var adminId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
        db.AuthAuditLogs.Add(new AuthAuditLog { UserId = adminId, Event = $"direct_{channel}:{sent}/{results.Count}" });
        await db.SaveChangesAsync(ct);

        var failed = results.Count - sent;
        var what = sms ? "SMS" : "email";
        var summary = failed == 0
            ? $"Sent the {what} to {sent} {(sent == 1 ? "person" : "people")}."
            : $"Sent to {sent}; {failed} didn't go through.";
        return Ok(ApiResponse<List<DirectResult>>.Ok(results, summary));
    }
}
