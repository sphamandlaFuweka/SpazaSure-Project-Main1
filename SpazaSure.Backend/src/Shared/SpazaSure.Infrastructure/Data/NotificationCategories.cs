namespace SpazaSure.Infrastructure.Data;

/// <summary>A kind of notification a person can choose to get on their phone or not.</summary>
public sealed record NotificationCategory(string Key, string Label, string Description, bool CanMute, string[] Types);

/// <summary>
/// The kinds of notification people choose between in Settings. Muting one stops its push and
/// SMS; it still lands in the app's inbox. Account and safety notices can't be muted.
/// </summary>
public static class NotificationCategories
{
    public static readonly NotificationCategory[] All =
    [
        new("orders", "Orders and deliveries", "Order confirmations, dispatch and delivery", true, ["order", "delivery"]),
        new("payments", "Payments and wallet", "Payments, payouts, deposits and refunds", true, ["wallet", "payout", "finance"]),
        new("deals", "Group buys and deals", "New deals near you and deals you joined", true, ["group_buy"]),
        new("messages", "Messages", "Chats with shops and SpazaSure", true, ["chat"]),
        new("reports", "My reports", "Updates on products you reported", true, ["report"]),
        new("news", "News and announcements", "SpazaSure news and tips", true, ["system", "news"]),
        new("account", "Account and safety", "Sign-in, verification, documents and product recalls. Always on.", false,
            ["account", "compliance", "product"]),
    ];

    /// <summary>The category a notification type belongs to, or null when none (never muted).</summary>
    public static NotificationCategory? For(string? type) =>
        All.FirstOrDefault(c => c.Types.Contains(type ?? "", StringComparer.OrdinalIgnoreCase));

    /// <summary>The muted category keys saved on a user, as a set.</summary>
    public static HashSet<string> Parse(string? muted) =>
        (muted ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The value to save: only categories that exist and can be muted, in a fixed order.</summary>
    public static string? Format(IEnumerable<string>? keys)
    {
        var wanted = (keys ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = All.Where(c => c.CanMute && wanted.Contains(c.Key)).Select(c => c.Key).ToList();
        return kept.Count == 0 ? null : string.Join(',', kept);
    }

    /// <summary>
    /// "HH:mm-HH:mm" quiet hours as start and end, or null when off or not readable. The end
    /// may be on the next day ("21:00-06:00").
    /// </summary>
    public static (TimeOnly From, TimeOnly To)? ParseQuietHours(string? value)
    {
        var parts = (value ?? "").Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !TimeOnly.TryParseExact(parts[0], "HH:mm", out var from) ||
            !TimeOnly.TryParseExact(parts[1], "HH:mm", out var to) ||
            from == to)
            return null;
        return (from, to);
    }

    /// <summary>The saved form, "21:00-06:00", or null to switch quiet hours off.</summary>
    public static string? FormatQuietHours(string? from, string? to)
    {
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) return null;
        var value = $"{from.Trim()}-{to.Trim()}";
        return ParseQuietHours(value) is null ? null : value;
    }

    /// <summary>Whether [utcNow] falls inside the quiet hours, read in South African time.</summary>
    public static bool InQuietHours(string? quietHours, DateTime utcNow)
    {
        if (ParseQuietHours(quietHours) is not { } q) return false;
        var now = TimeOnly.FromDateTime(utcNow.AddHours(2));
        return q.From < q.To
            ? now >= q.From && now < q.To
            : now >= q.From || now < q.To;
    }

    /// <summary>
    /// Whether a notification waits quietly in the inbox now: a kind that can be muted, during
    /// the person's quiet hours. Account and safety notices always get through.
    /// </summary>
    public static bool HeldForQuietHours(string? quietHours, string? type, DateTime utcNow) =>
        For(type) is not { CanMute: false } && InQuietHours(quietHours, utcNow);

    /// <summary>Whether this person muted this type of notification on their phone.</summary>
    public static bool IsMuted(string? mutedSetting, string? type) =>
        For(type) is { CanMute: true } category && Parse(mutedSetting).Contains(category.Key);
}
