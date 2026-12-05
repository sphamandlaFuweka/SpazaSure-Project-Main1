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

    /// <summary>Whether this person muted this type of notification on their phone.</summary>
    public static bool IsMuted(string? mutedSetting, string? type) =>
        For(type) is { CanMute: true } category && Parse(mutedSetting).Contains(category.Key);
}
