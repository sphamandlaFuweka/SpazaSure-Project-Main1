using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Reads a proof-of-address document with Didit's proof-of-address API (POST /v3/poa/): who it is
/// addressed to, the address (checked against a map), issuer and dates, plus Didit's checks of the file
/// for editing. Didit's own decline actions are switched off so DocumentRules makes the decision, the
/// same as for every other document. Off (Enabled is false) when no Didit API key is configured.
/// </summary>
public class DiditPoaReader(HttpClient http, IConfiguration config, ILogger<DiditPoaReader> logger)
{
    private const string DefaultBaseUrl = "https://verification.didit.me/";

    // Didit warnings about the file or document itself. Address and name mismatches are left out:
    // DocumentRules compares those with the profile.
    private static readonly HashSet<string> IgnoredRisks =
    [
        "NAME_MISMATCH_WITH_PROVIDED", "POA_NAME_MISMATCH", "ADDRESS_MISMATCH_WITH_PROVIDED", "POA_ADDRESS_MISMATCH",
        "POA_DOCUMENT_EXPIRED", "POA_DOCUMENT_TOO_OLD", "DOCUMENT_TOO_OLD",
    ];

    private string? ApiKey => config["Didit:ApiKey"] is { Length: > 0 } key ? key : null;

    public bool Enabled => ApiKey is not null;

    /// <summary>Returns the reading, or null with a reason when Didit couldn't read it.</summary>
    public virtual async Task<(DocumentReading? Reading, string? Unavailable)> ReadAsync(
        byte[] file, string fileName, string? expectedAddress, string? vendorData, CancellationToken ct = default)
    {
        if (!Enabled) return (null, "Proof-of-address checks are off (no Didit API key).");

        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var mediaType = ext switch
        {
            ".pdf" => "application/pdf",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            _ => null,
        };
        if (mediaType is null) return (null, "Word files can't be checked automatically. Ask for a PDF or a photo instead.");

        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        form.Add(content, "document", "document" + ext);
        if (!string.IsNullOrWhiteSpace(expectedAddress)) form.Add(new StringContent(expectedAddress), "expected_address");
        form.Add(new StringContent("ZAF"), "expected_country");
        if (!string.IsNullOrWhiteSpace(vendorData)) form.Add(new StringContent(vendorData), "vendor_data");
        // Let DocumentRules decide: Didit reports, but doesn't decline
        foreach (var action in new[] { "poa_document_issues_action", "poa_document_authenticity_action",
                     "poa_unsupported_language_action", "poa_address_mismatch_action", "poa_issuer_not_identified_action" })
            form.Add(new StringContent("NO_ACTION"), action);

        var baseUrl = config["Didit:BaseUrl"] is { Length: > 0 } b ? b : DefaultBaseUrl;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(baseUrl), "v3/poa/")) { Content = form };
        request.Headers.Add("x-api-key", ApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            {
                logger.LogError("Didit proof-of-address check refused ({Status}): {Body}", (int)response.StatusCode, body);
                return (null, "The automatic check isn't available right now.");
            }
            if (response.StatusCode == HttpStatusCode.BadRequest)
                return (new DocumentReading { Readable = false, ReadBy = "didit" }, null);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Didit proof-of-address check failed ({Status}): {Body}", (int)response.StatusCode, body);
                return (null, "The automatic check isn't available right now.");
            }

            using var json = JsonDocument.Parse(body);
            return (Map(json.RootElement.GetProperty("poa")), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            logger.LogWarning(ex, "Didit proof-of-address check could not be completed");
            return (null, "The automatic check isn't available right now.");
        }
    }

    /// <summary>Turns Didit's answer into the same reading the other documents get.</summary>
    public static DocumentReading Map(JsonElement poa)
    {
        var type = Text(poa, "document_type");
        var reading = new DocumentReading
        {
            ReadBy = "didit",
            Readable = true,
            MatchesRequestedType = !string.IsNullOrEmpty(type) && type != "UNKNOWN",
            DocumentKind = Describe(type, Text(poa, "document_subtype")),
            HolderName = Text(poa, "name_on_document"),
            Address = Text(poa, "poa_formatted_address") ?? Text(poa, "poa_address"),
            IssueDate = Text(poa, "issue_date"),
            ExpiryDate = Text(poa, "expiration_date"),
            Issuer = Text(poa, "issuer"),
        };
        if (poa.TryGetProperty("warnings", out var warnings) && warnings.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in warnings.EnumerateArray())
            {
                var risk = Text(w, "risk") ?? "";
                if (IgnoredRisks.Contains(risk)) continue;
                var text = Text(w, "short_description") ?? risk.Replace('_', ' ').ToLowerInvariant();
                if (risk.Contains("MANIPULATION") || risk.Contains("METADATA") || risk.Contains("TAMPER"))
                    reading.TamperingSigns.Add(text);
                else if (Text(w, "log_type") == "error")
                    reading.ProviderWarnings.Add(text);
            }
        }
        return reading;
    }

    private static string Describe(string? type, string? subtype)
    {
        var kind = subtype ?? type;
        return string.IsNullOrEmpty(kind) || kind == "UNKNOWN"
            ? "an unrecognised document"
            : char.ToUpperInvariant(kind[0]) + kind[1..].Replace('_', ' ').ToLowerInvariant();
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
