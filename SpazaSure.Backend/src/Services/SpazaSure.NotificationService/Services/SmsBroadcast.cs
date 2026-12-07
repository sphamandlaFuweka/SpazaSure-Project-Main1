using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.NotificationService.Services;

/// <summary>One person to text: their phone and the account it belongs to.</summary>
public sealed record SmsRecipient(Guid UserId, string Phone, string Audience);

/// <summary>How the last broadcast went, for the admin page to show.</summary>
public sealed record SmsBroadcastRun(
    DateTime StartedAt, string StartedBy, string Text, int Total, int Sent, int Failed, bool Running);

/// <summary>
/// Announcement SMS from the admin console to shop owners and customers. Direct marketing under
/// POPIA s69: only people who agreed to marketing are texted, every SMS says how to opt out, and
/// a STOP reply (reported by Africa's Talking) turns marketing off for that number.
/// </summary>
public class SmsBroadcast(IServiceScopeFactory scopes, IConfiguration config, ILogger<SmsBroadcast> logger)
{
    public const string OptOutFooter = "Reply STOP to opt out.";
    /// <summary>
    /// From a registered alphanumeric sender ID (e.g. "SpazaSure") people can't reply, so STOP can't
    /// work: they switch offers off in the app instead.
    /// </summary>
    public const string AppOptOutFooter = "Opt out: SpazaSure app > Profile > Notifications.";
    public const string Prefix = "SpazaSure:";
    public static readonly string[] Audiences = ["shops", "customers"];

    private readonly object _lock = new();
    private SmsBroadcastRun? _last;

    public SmsBroadcastRun? Last { get { lock (_lock) return _last; } }

    public bool Configured => SmsProviders.IsConfigured(config);

    private int MaxRecipients => config.GetValue("Sms:BroadcastMaxRecipients", 5000);

    /// <summary>Can a STOP reply reach us? Only from Africa's Talking without a sender ID.</summary>
    public bool CanReply => SmsProviders.CanReply(config);

    /// <summary>The SMS as it will be sent, with the opt-out line that works for the current sender.</summary>
    public string ComposeText(string message) => Compose(message, CanReply);

    public static string Compose(string message, bool canReply = true)
    {
        var body = SmsNotifier.Plain(message);
        if (!body.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) body = $"{Prefix} {body}";

        // Preserve an opt-out footer already typed by the admin, without adding it twice.
        var footer = canReply ? OptOutFooter : AppOptOutFooter;
        if (body.EndsWith(OptOutFooter, StringComparison.OrdinalIgnoreCase))
        {
            footer = OptOutFooter;
            body = body[..^OptOutFooter.Length].TrimEnd();
        }
        else if (body.EndsWith(AppOptOutFooter, StringComparison.OrdinalIgnoreCase))
        {
            footer = AppOptOutFooter;
            body = body[..^AppOptOutFooter.Length].TrimEnd();
        }
        else if (body.Contains("Reply STOP", StringComparison.OrdinalIgnoreCase) || body.Contains("Opt out", StringComparison.OrdinalIgnoreCase))
        {
            // Avoid adding a second opt-out instruction if the admin supplied a custom one.
            return Limit(body);
        }

        // Keep the opt-out instruction intact when a long message needs truncating.
        var maxBodyLength = SmsNotifier.MaxLength - footer.Length - 1;
        if (body.Length > maxBodyLength)
            body = body[..(maxBodyLength - 3)].TrimEnd() + "...";
        return $"{body} {footer}";
    }

    private static string Limit(string text) =>
        text.Length <= SmsNotifier.MaxLength
            ? text
            : text[..(SmsNotifier.MaxLength - 3)].TrimEnd() + "...";

    /// <summary>Everyone in the chosen groups who agreed to marketing, one entry per phone number.</summary>
    public static async Task<List<SmsRecipient>> RecipientsAsync(SpazaSureDbContext db, IEnumerable<string> audiences, CancellationToken ct = default)
    {
        var wanted = audiences.Select(a => a.Trim().ToLowerInvariant()).ToHashSet();
        var found = new List<SmsRecipient>();
        var inactive = new[] { "suspended", "deleted" };

        if (wanted.Contains("shops"))
        {
            var shops = await db.SpazaShops.AsNoTracking()
                .Where(s => s.Status != "suspended" && s.RegistrationDetails != null)
                .Join(db.Users.AsNoTracking().Where(u => !inactive.Contains(u.Status)), s => s.UserId, u => u.Id,
                    (s, u) => new { s.UserId, ShopPhone = s.Phone, UserPhone = u.Phone, s.RegistrationDetails })
                .ToListAsync(ct);
            foreach (var s in shops.Where(s => ShopAgreedToMarketing(s.RegistrationDetails)))
                if ((SaValidation.NormalizePhone(s.ShopPhone) ?? SaValidation.NormalizePhone(s.UserPhone)) is { } phone)
                    found.Add(new(s.UserId, phone, "shops"));
        }

        if (wanted.Contains("customers"))
        {
            var customers = await db.CustomerProfiles.AsNoTracking()
                .Where(p => p.MarketingOptIn)
                .Join(db.Users.AsNoTracking().Where(u => !inactive.Contains(u.Status)), p => p.UserId, u => u.Id,
                    (p, u) => new { u.Id, u.Phone })
                .ToListAsync(ct);
            foreach (var c in customers)
                if (SaValidation.NormalizePhone(c.Phone) is { } phone)
                    found.Add(new(c.Id, phone, "customers"));
        }

        return found.DistinctBy(r => r.Phone).ToList();
    }

    /// <summary>The shop owner agreed to news and offers.</summary>
    public static bool ShopAgreedToMarketing(string? registrationDetails) => MarketingConsent.ShopAgreed(registrationDetails);

    /// <summary>Starts sending in the background. Returns null with a reason when it can't start.</summary>
    public async Task<(int? Queued, string? Error)> StartAsync(IReadOnlyList<string> audiences, string message, string startedBy, CancellationToken ct)
    {
        if (!Configured) return (null, "SMS isn't set up: add the SMSPortal client ID and API secret.");
        var text = ComposeText(message);
        if (text.Length > SmsNotifier.MaxLength)
            return (null, $"The SMS is {text.Length} characters including the opt-out line; shorten it to {SmsNotifier.MaxLength} or less. Longer SMS may be billed as multiple segments.");

        List<SmsRecipient> recipients;
        using (var scope = scopes.CreateScope())
            recipients = await RecipientsAsync(scope.ServiceProvider.GetRequiredService<SpazaSureDbContext>(), audiences, ct);
        if (recipients.Count == 0) return (null, "Nobody in these groups has agreed to receive marketing SMS.");
        if (recipients.Count > MaxRecipients)
            return (null, $"That is {recipients.Count} people, more than the limit of {MaxRecipients} per broadcast.");

        lock (_lock)
        {
            if (_last is { Running: true }) return (null, "A broadcast is still sending. Wait for it to finish.");
            _last = new(DateTime.UtcNow, startedBy, text, recipients.Count, 0, 0, true);
        }
        _ = Task.Run(() => SendAllAsync(recipients, text));
        return (recipients.Count, null);
    }

    private async Task SendAllAsync(List<SmsRecipient> recipients, string text)
    {
        int sent = 0, failed = 0;
        foreach (var r in recipients)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ISmsSender>().SendAsync(r.Phone, text);
                sent++;
            }
            catch (Exception ex) when (ex is SmsDeliveryException or HttpRequestException or TaskCanceledException)
            {
                failed++;
                logger.LogWarning(ex, "Broadcast SMS to {UserId} was not sent.", r.UserId);
            }
            lock (_lock) _last = _last! with { Sent = sent, Failed = failed };
        }
        lock (_lock) _last = _last! with { Running = false };
        logger.LogInformation("SMS broadcast finished: {Sent} sent, {Failed} failed of {Total}.", sent, failed, recipients.Count);
    }

    /// <summary>
    /// A STOP reply: turns marketing off for every shop and customer account with this phone number
    /// and records the withdrawal. Returns how many accounts were changed.
    /// </summary>
    public static async Task<int> OptOutAsync(SpazaSureDbContext db, string? rawPhone, CancellationToken ct = default)
    {
        var phone = SaValidation.NormalizePhone(rawPhone);
        if (phone is null) return 0;
        var changed = 0;

        var users = (await db.Users.Where(u => u.Phone != null).Select(u => new { u.Id, u.Phone }).ToListAsync(ct))
            .Where(u => SaValidation.NormalizePhone(u.Phone) == phone).Select(u => u.Id).ToHashSet();

        foreach (var profile in await db.CustomerProfiles.Where(p => p.MarketingOptIn && users.Contains(p.UserId)).ToListAsync(ct))
        {
            MarketingConsent.SetCustomer(db, profile, false, "sms_stop");
            changed++;
        }

        var shops = (await db.SpazaShops.Where(s => s.RegistrationDetails != null).ToListAsync(ct))
            .Where(s => users.Contains(s.UserId) || SaValidation.NormalizePhone(s.Phone) == phone)
            .Where(s => ShopAgreedToMarketing(s.RegistrationDetails));
        foreach (var shop in shops)
        {
            MarketingConsent.SetShop(db, shop, false, "sms_stop");
            changed++;
        }

        await db.SaveChangesAsync(ct);
        return changed;
    }
}
