using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.NotificationService.Email;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.NotificationService.Services;

/// <summary>One number or address to message, with the account it belongs to when we know it.</summary>
/// <param name="OptedOut">They turned off SMS updates or unsubscribed from emails.</param>
public sealed record DirectRecipient(string To, string? Name, string? Role, bool OptedOut);

/// <summary>What happened to one message.</summary>
public sealed record DirectResult(string To, string? Name, bool Sent, string? Error);

/// <summary>A person found by the admin's search.</summary>
public sealed record DirectPerson(Guid UserId, string Name, string Role, string? Phone, string? Email);

/// <summary>
/// One-to-one messages an admin writes to particular people: an SMS to their phone numbers or an
/// email to their addresses. For service messages (an order, an account, a follow-up), so there is
/// no marketing opt-out footer; announcements to whole groups go through <see cref="SmsBroadcast"/>.
/// "{name}" in the text becomes each person's first name when the number or address is a SpazaSure account.
/// </summary>
public class DirectMessenger(
    SpazaSureDbContext db, ISmsSender sms, IEmailSender email, IConfiguration config, ILogger<DirectMessenger> logger)
{
    public const int MaxRecipients = 50;
    public const int MaxSubjectLength = 150;
    public const int MaxEmailLength = 5000;
    public const string Sms = "sms";
    public const string Email = "email";

    public bool SmsConfigured => SmsProviders.IsConfigured(config);
    public bool EmailConfigured => email.IsConfigured;

    public static bool IsChannel(string? channel) => channel is Sms or Email;

    /// <summary>
    /// The valid numbers or addresses (normalised, without repeats) and the entries that aren't.
    /// Entries may be separated by commas, semicolons or new lines.
    /// </summary>
    public static (List<string> Valid, List<string> Invalid) Parse(string channel, IEnumerable<string>? raw)
    {
        var valid = new List<string>();
        var invalid = new List<string>();
        foreach (var entry in (raw ?? []).SelectMany(r => (r ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)))
        {
            var value = entry.Trim();
            if (value.Length == 0) continue;
            var normalised = channel == Sms ? SaValidation.NormalizePhone(value) : NormaliseEmail(value);
            if (normalised is null) invalid.Add(value);
            else if (!valid.Contains(normalised)) valid.Add(normalised);
        }
        return (valid, invalid.Distinct().ToList());
    }

    private static string? NormaliseEmail(string value)
    {
        if (value.Length > 254 || value.Contains(' ')) return null;
        try
        {
            var address = new MailAddress(value);
            // MailAddress accepts "Name <a@b>" and "a@b" without a dot; only a bare, dotted domain is wanted
            if (address.Address != value || !address.Host.Contains('.')) return null;
            return address.Address.ToLowerInvariant();
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Who each number or address is, when it belongs to an account.</summary>
    public async Task<List<DirectRecipient>> IdentifyAsync(string channel, IReadOnlyList<string> valid, CancellationToken ct = default)
    {
        var people = await AccountsAsync(channel, valid, ct);
        return valid.Select(to => people.TryGetValue(to, out var p)
            ? new DirectRecipient(to, p.Name, p.Role, p.OptedOut)
            : new DirectRecipient(to, null, null, false)).ToList();
    }

    private sealed record Account(string? Name, string Role, bool OptedOut);

    private async Task<Dictionary<string, Account>> AccountsAsync(string channel, IReadOnlyList<string> valid, CancellationToken ct)
    {
        var found = new Dictionary<string, Account>();
        if (valid.Count == 0) return found;

        var query = db.Users.AsNoTracking().Where(u => u.Status != "deleted");
        if (channel == Sms)
        {
            // Phones are stored as +27…, but older rows may hold 0…
            var forms = valid.SelectMany(p => new[] { p, "0" + p[3..] }).ToList();
            query = query.Where(u => u.Phone != null && forms.Contains(u.Phone));
        }
        else
        {
            query = query.Where(u => u.Email != null && valid.Contains(u.Email.ToLower()));
        }

        var users = await query.Select(u => new
        {
            u.Phone, u.Email, Role = u.Role.Name, u.DisplayName, u.SmsUpdatesOffAt, u.EmailUnsubscribedAt,
            Preferred = u.CustomerProfile != null ? u.CustomerProfile.PreferredName : null,
            First = u.CustomerProfile != null ? u.CustomerProfile.FirstName : null,
            Owner = u.SpazaShop != null ? u.SpazaShop.OwnerName : null,
            Company = u.Supplier != null ? u.Supplier.CompanyName : null,
        }).ToListAsync(ct);

        foreach (var u in users)
        {
            var key = channel == Sms ? SaValidation.NormalizePhone(u.Phone) : u.Email?.ToLowerInvariant();
            if (key is null || found.ContainsKey(key)) continue;
            var name = new[] { u.Preferred, u.First, u.DisplayName, u.Owner, u.Company }
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim();
            var optedOut = channel == Sms ? u.SmsUpdatesOffAt != null : u.EmailUnsubscribedAt != null;
            found[key] = new Account(name, u.Role, optedOut);
        }
        return found;
    }

    /// <summary>Accounts whose name, shop, company, phone or email contains the search text.</summary>
    public async Task<List<DirectPerson>> SearchAsync(string? text, CancellationToken ct = default)
    {
        var q = (text ?? "").Trim().ToLower();
        if (q.Length < 2) return [];
        var digits = new string(q.Where(char.IsDigit).ToArray());
        // "082 123" and "+2782123" both find +2782123…
        var phonePart = digits.StartsWith('0') && digits.Length > 1 ? digits[1..] : digits.StartsWith("27") ? digits[2..] : digits;

        var rows = await db.Users.AsNoTracking()
            .Where(u => u.Status != "deleted")
            .Where(u =>
                (u.Email != null && u.Email.ToLower().Contains(q)) ||
                (u.DisplayName != null && u.DisplayName.ToLower().Contains(q)) ||
                (phonePart.Length >= 3 && u.Phone != null && u.Phone.Contains(phonePart)) ||
                (u.SpazaShop != null && (u.SpazaShop.ShopName.ToLower().Contains(q) || u.SpazaShop.OwnerName.ToLower().Contains(q))) ||
                (u.Supplier != null && u.Supplier.CompanyName.ToLower().Contains(q)) ||
                (u.CustomerProfile != null && (u.CustomerProfile.FirstName.ToLower().Contains(q) || u.CustomerProfile.LastName.ToLower().Contains(q))))
            .OrderBy(u => u.Email)
            .Take(20)
            .Select(u => new
            {
                u.Id, u.Phone, u.Email, Role = u.Role.Name, u.DisplayName,
                Shop = u.SpazaShop != null ? u.SpazaShop.ShopName : null,
                Owner = u.SpazaShop != null ? u.SpazaShop.OwnerName : null,
                Company = u.Supplier != null ? u.Supplier.CompanyName : null,
                First = u.CustomerProfile != null ? u.CustomerProfile.FirstName : null,
                Last = u.CustomerProfile != null ? u.CustomerProfile.LastName : null,
            })
            .ToListAsync(ct);

        return rows.Select(r =>
        {
            var person = string.Join(' ', new[] { r.First, r.Last }.Where(n => !string.IsNullOrWhiteSpace(n)));
            var name = new[] { r.Shop is null ? null : $"{r.Shop} ({r.Owner})", r.Company, person, r.DisplayName, r.Email, r.Phone }
                .First(n => !string.IsNullOrWhiteSpace(n))!;
            return new DirectPerson(r.Id, name, r.Role, r.Phone, r.Email);
        }).ToList();
    }

    private static readonly Regex NamePlaceholder = new(@"\{\s*name\s*\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"{name}" becomes their first name, or "there" when we don't know it ("Hi there").</summary>
    public static string Personalise(string text, string? name)
    {
        var first = (name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return NamePlaceholder.Replace(text, string.IsNullOrEmpty(first) ? "there" : first);
    }

    /// <summary>The SMS as it will arrive: plain characters, starting "SpazaSure:", within one long SMS.</summary>
    public static string ComposeSms(string message, string? name)
    {
        var body = SmsNotifier.Plain(Personalise(message, name)).Trim();
        if (!body.StartsWith(SmsBroadcast.Prefix, StringComparison.OrdinalIgnoreCase)) body = $"{SmsBroadcast.Prefix} {body}";
        return body.Length <= SmsNotifier.MaxLength ? body : body[..(SmsNotifier.MaxLength - 3)].TrimEnd() + "...";
    }

    /// <summary>The email as it will arrive, in the SpazaSure layout. Blank lines start new paragraphs.</summary>
    public static RenderedEmail ComposeEmail(string subject, string message, string? name)
    {
        var body = Personalise(message, name).Replace("\r\n", "\n").Trim();
        var paragraphs = Regex.Split(body, @"\n\s*\n").Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        const string footer = "This message was sent to you personally by the SpazaSure team. Reply to this email to answer us.";
        var cleanSubject = Personalise(subject, name).Replace("\r", " ").Replace("\n", " ").Trim();

        var text = new StringBuilder();
        foreach (var p in paragraphs) text.AppendLine(p).AppendLine();
        text.AppendLine("The SpazaSure team").AppendLine().AppendLine(footer);

        static string E(string s) => WebUtility.HtmlEncode(s);
        var html = new StringBuilder()
            .Append("<!doctype html><html><body style=\"margin:0;padding:0;background:#F4F5FA;\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#F4F5FA;padding:24px 12px;\"><tr><td align=\"center\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:560px;background:#FFFFFF;border-radius:16px;overflow:hidden;font-family:Arial,Helvetica,sans-serif;color:#1B1B2F;\">")
            .Append("<tr><td style=\"background:#25449A;padding:20px 28px;color:#FFFFFF;font-size:20px;font-weight:bold;\">SpazaSure</td></tr>")
            .Append("<tr><td style=\"padding:28px;\">");
        foreach (var p in paragraphs)
            html.Append($"<p style=\"margin:0 0 14px;font-size:15px;line-height:1.6;\">{E(p).Replace("\n", "<br>")}</p>");
        html.Append("<p style=\"margin:8px 0 0;font-size:15px;\">The SpazaSure team</p>")
            .Append("</td></tr>")
            .Append($"<tr><td style=\"padding:16px 28px 24px;font-size:12px;line-height:1.5;color:#8888AA;\">{E(footer)}</td></tr>")
            .Append("</table></td></tr></table></body></html>");

        return new RenderedEmail(cleanSubject, html.ToString(), text.ToString());
    }

    /// <summary>Sends to each person in turn. A failure for one doesn't stop the rest.</summary>
    public async Task<List<DirectResult>> SendAsync(
        string channel, IReadOnlyList<DirectRecipient> recipients, string? subject, string message, CancellationToken ct = default)
    {
        var results = new List<DirectResult>();
        foreach (var r in recipients)
        {
            try
            {
                if (channel == Sms)
                {
                    await sms.SendAsync(r.To, ComposeSms(message, r.Name), ct);
                }
                else
                {
                    var mail = ComposeEmail(subject ?? "", message, r.Name);
                    await email.SendAsync(r.To, mail.Subject, mail.Html, mail.Text, ct);
                }
                results.Add(new(r.To, r.Name, true, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Direct {Channel} message to {To} was not sent.", channel,
                    channel == Sms ? LogMask.Phone(r.To) : LogMask.Email(r.To));
                results.Add(new(r.To, r.Name, false, channel == Sms
                    ? "The SMS provider didn't accept it."
                    : "The email server didn't accept it."));
            }
        }
        return results;
    }
}
