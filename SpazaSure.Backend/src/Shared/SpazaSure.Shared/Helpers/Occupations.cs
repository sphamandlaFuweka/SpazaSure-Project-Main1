namespace SpazaSure.Shared.Helpers;

/// <summary>What a shopper does, chosen at registration and in their profile.</summary>
public static class Occupations
{
    public static readonly string[] All = ["student", "employed", "self_employed", "unemployed", "pensioner", "other"];

    /// <summary>The value to store: one of <see cref="All"/>, or null for none or anything unknown.</summary>
    public static string? Normalize(string? value) =>
        value?.Trim().ToLowerInvariant() is { } v && All.Contains(v) ? v : null;
}
