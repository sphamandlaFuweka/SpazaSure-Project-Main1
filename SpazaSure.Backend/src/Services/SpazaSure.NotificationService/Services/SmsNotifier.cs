using System.Collections.Concurrent;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.NotificationService.Services;

/// <summary>
/// Texts important updates (orders, payouts, rejected documents, verification) to people who
/// can't get a phone push: the app isn't installed, or notifications are off. On when
/// Sms:NotificationsEnabled is true and Africa's Talking is configured. Each SMS costs money, so
/// sends are capped per person and per day.
/// </summary>
public class SmsNotifier(IConfiguration config, IServiceScopeFactory scopes, ILogger<SmsNotifier> logger)
{
    /// <summary>The events worth an SMS: someone's money, order or account changed.</summary>
    public static readonly HashSet<string> SmsEvents =
    [
        "order.placed", "order.dispatched", "order.delivered",
        "payout.paid", "payout.failed",
        "compliance.rejected",
        "account.verified",
    ];

    /// <summary>One GSM-7 SMS holds 160 characters; anything outside that alphabet halves it.</summary>
    public const int MaxLength = 160;

    private const int PerPersonPerDay = 5;

    // Counts kept in memory: a restart resets them, which at worst allows one extra day's quota.
    private readonly ConcurrentDictionary<string, int> _perPerson = new();
    private int _today;
    private DateOnly _day = DateOnly.MinValue;
    private readonly object _dayLock = new();

    private int DailyLimit => config.GetValue("Sms:DailyLimit", 300);

    public bool Enabled =>
        config.GetValue<bool>("Sms:NotificationsEnabled") &&
        !string.IsNullOrWhiteSpace(config["AfricaTalking:Username"]) &&
        !string.IsNullOrWhiteSpace(config["AfricaTalking:ApiKey"]);

    public static bool Qualifies(string? routingKey) => routingKey is not null && SmsEvents.Contains(routingKey);

    /// <summary>Sends the update by SMS when it qualifies. Returns true when an SMS went out.</summary>
    public async Task<bool> SendAsync(string routingKey, string userId, string title, string message, CancellationToken ct = default)
    {
        if (!Enabled || !Qualifies(routingKey) || !Guid.TryParse(userId, out var id)) return false;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SpazaSureDbContext>();
        // Switched off in the app's Notifications settings
        if (await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.SmsUpdatesOffAt != null, ct)) return false;
        var phone = await FindPhoneAsync(db, id, ct);
        if (phone is null) return false;

        if (!TryTakeQuota(phone))
        {
            logger.LogWarning("SMS for {UserId} skipped: daily SMS limit reached.", userId);
            return false;
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<ISmsSender>().SendAsync(phone, Compose(title, message), ct);
            logger.LogInformation("SMS sent to {UserId} for {Event}.", userId, routingKey);
            return true;
        }
        catch (SmsDeliveryException ex)
        {
            logger.LogWarning(ex, "SMS to {UserId} for {Event} was not sent.", userId, routingKey);
            return false;
        }
    }

    /// <summary>The account's phone, else the phone on its supplier or shop profile.</summary>
    public static async Task<string?> FindPhoneAsync(SpazaSureDbContext db, Guid userId, CancellationToken ct = default)
    {
        var candidates = new[]
        {
            await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Phone).FirstOrDefaultAsync(ct),
            await db.Suppliers.AsNoTracking().Where(s => s.UserId == userId).Select(s => s.Phone).FirstOrDefaultAsync(ct),
            await db.SpazaShops.AsNoTracking().Where(s => s.UserId == userId).Select(s => s.Phone).FirstOrDefaultAsync(ct),
        };
        return candidates.Select(SaValidation.NormalizePhone).FirstOrDefault(p => p is not null);
    }

    /// <summary>"SpazaSure: {title}. {message}", plain characters only, cut to one SMS.</summary>
    public static string Compose(string title, string message)
    {
        var text = $"SpazaSure: {Plain(title).TrimEnd('.', '!', ' ')}. {Plain(message)}";
        return text.Length <= MaxLength ? text : text[..(MaxLength - 3)].TrimEnd() + "...";
    }

    // Characters in the basic GSM-7 alphabet. Anything else (emoji, ✓, curly quotes) would switch the
    // SMS to UCS-2, which holds only 70 characters, so it is replaced or dropped.
    private const string Gsm =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";

    /// <summary>The text in plain GSM-7 characters on one line (curly quotes and dashes replaced, emoji dropped).</summary>
    public static string Plain(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            var mapped = c switch
            {
                '‘' or '’' or '`' => '\'',
                '“' or '”' => '"',
                '–' or '—' => '-',
                '…' => '.',
                '\n' or '\r' or '\t' => ' ',
                _ => c,
            };
            if (Gsm.Contains(mapped)) sb.Append(mapped);
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private bool TryTakeQuota(string phone)
    {
        lock (_dayLock)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));
            if (today != _day)
            {
                _day = today;
                _today = 0;
                _perPerson.Clear();
            }
            var mine = _perPerson.GetValueOrDefault(phone);
            if (_today >= DailyLimit || mine >= PerPersonPerDay) return false;
            _today++;
            _perPerson[phone] = mine + 1;
            return true;
        }
    }
}
