using SpazaSure.Shared.Helpers;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Notices when Claude (the Anthropic API) stops working for a reason only an admin can fix,
/// such as the account running out of credit or the API key being wrong, and tells the admins.
/// Every Claude feature (packaging photos, documents, student cards, Kwazi) falls back to
/// something weaker when Claude is down, so without this nobody would find out.
/// </summary>
public static class ClaudeHealth
{
    public const string OutOfCredit = "out_of_credit";
    public const string BadKey = "bad_key";

    private static readonly TimeSpan AlertEvery = TimeSpan.FromHours(6);
    private static readonly object Gate = new();
    private static string? _problem;
    private static DateTime _problemAt;
    private static DateTime _alertedAt = DateTime.MinValue;

    /// <summary>OutOfCredit or BadKey when the error is one an admin must fix, else null.</summary>
    public static string? Classify(Exception ex)
    {
        var text = ex.ToString();
        if (text.Contains("credit balance", StringComparison.OrdinalIgnoreCase)
            || text.Contains("billing", StringComparison.OrdinalIgnoreCase))
            return OutOfCredit;
        if (text.Contains("invalid x-api-key", StringComparison.OrdinalIgnoreCase)
            || text.Contains("authentication_error", StringComparison.OrdinalIgnoreCase)
            || text.Contains("permission_error", StringComparison.OrdinalIgnoreCase))
            return BadKey;
        return null;
    }

    /// <summary>Remembers the error when it's one an admin must fix. Returns its kind, or null.</summary>
    public static string? Record(Exception ex)
    {
        var problem = Classify(ex);
        if (problem is null) return null;
        lock (Gate)
        {
            _problem = problem;
            _problemAt = DateTime.UtcNow;
        }
        return problem;
    }

    /// <summary>Clears the problem once a call works again.</summary>
    public static void RecordSuccess()
    {
        lock (Gate) _problem = null;
    }

    /// <summary>The current problem, if one was seen in the last day.</summary>
    public static string? CurrentProblem
    {
        get
        {
            lock (Gate) return _problem is not null && _problemAt > DateTime.UtcNow.AddDays(-1) ? _problem : null;
        }
    }

    /// <summary>Tells the admins about the current problem, at most every 6 hours.</summary>
    public static async Task AlertAdminsIfDueAsync(SpazaSureDbContext db, EventPublisher events, CancellationToken ct = default)
    {
        string? problem;
        lock (Gate)
        {
            problem = CurrentProblem;
            if (problem is null || DateTime.UtcNow - _alertedAt < AlertEvery) return;
            _alertedAt = DateTime.UtcNow;
        }

        var (title, message) = problem == OutOfCredit
            ? ("Claude is out of credit",
               "Automatic checks of packaging photos, documents and student cards are off, and Kwazi is on its basic answers, " +
               "until the Anthropic account is topped up at console.anthropic.com/settings/billing.")
            : ("Claude's API key isn't working",
               "Automatic checks of packaging photos, documents and student cards are off, and Kwazi is on its basic answers. " +
               "Check the PROD_ANTHROPIC_API_KEY secret and redeploy the backend.");
        await AdminAlerts.NotifyAdminsAsync(db, events, "system", title, message, priority: "high", ct: ct);
    }
}
