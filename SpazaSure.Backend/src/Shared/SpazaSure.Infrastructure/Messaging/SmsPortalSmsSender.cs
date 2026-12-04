using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace SpazaSure.Infrastructure.Messaging;

/// <summary>
/// Which SMS provider sends our texts. SMSPortal (a South African provider on local network routes)
/// is used when SmsPortal:ClientId and :ApiSecret are set; otherwise Africa's Talking.
/// </summary>
public static class SmsProviders
{
    public static bool SmsPortalConfigured(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(config["SmsPortal:ClientId"]) && !string.IsNullOrWhiteSpace(config["SmsPortal:ApiSecret"]);

    public static bool AfricaTalkingConfigured(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(config["AfricaTalking:Username"]) && !string.IsNullOrWhiteSpace(config["AfricaTalking:ApiKey"]);

    /// <summary>Some provider can send SMS.</summary>
    public static bool IsConfigured(IConfiguration config) => SmsPortalConfigured(config) || AfricaTalkingConfigured(config);

    /// <summary>"SMSPortal" or "Africa's Talking", for messages and logs.</summary>
    public static string Name(IConfiguration config) => SmsPortalConfigured(config) ? "SMSPortal" : "Africa's Talking";

    /// <summary>
    /// Can a STOP reply reach us? Only from Africa's Talking without a sender ID (its opt-out callback).
    /// SMSPortal replies and alphanumeric sender IDs can't, so people opt out in the app instead.
    /// </summary>
    public static bool CanReply(IConfiguration config) =>
        !SmsPortalConfigured(config) && string.IsNullOrWhiteSpace(config["AfricaTalking:SenderId"]);
}

/// <summary>
/// SMS through SMSPortal's REST API v3 (SmsPortal:ClientId, :ApiSecret, optional :SenderId).
/// Throws SmsDeliveryException when the message isn't accepted.
/// </summary>
public class SmsPortalSmsSender(HttpClient httpClient, IConfiguration config) : ISmsSender
{
    private const string Endpoint = "https://rest.smsportal.com/v3/BulkMessages";

    public async Task SendAsync(string phone, string message, CancellationToken cancellationToken = default)
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{config["SmsPortal:ClientId"]}:{config["SmsPortal:ApiSecret"]}"));
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var senderId = config["SmsPortal:SenderId"];
        object body = string.IsNullOrWhiteSpace(senderId)
            ? new { messages = new[] { new { destination = Destination(phone), content = message } } }
            : new
            {
                sendOptions = new { senderId },
                messages = new[] { new { destination = Destination(phone), content = message } },
            };
        request.Content = JsonContent.Create(body);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new SmsDeliveryException("SMSPortal request failed.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SmsDeliveryException("SMSPortal request timed out.", ex);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new SmsDeliveryException($"SMSPortal returned HTTP {(int)response.StatusCode}: {Trim(text)}");

            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                // The send result is either the whole body or wrapped in "sendResponse"
                var send = root.TryGetProperty("sendResponse", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object ? wrapped : root;

                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
                    throw new SmsDeliveryException($"SMSPortal did not accept the SMS: {Trim(errors[0].ToString())}");

                if (send.TryGetProperty("errorReport", out var report) && report.TryGetProperty("faults", out var faults) &&
                    faults.ValueKind == JsonValueKind.Array && faults.GetArrayLength() > 0)
                {
                    var reason = faults[0].TryGetProperty("errorMessage", out var m) ? m.GetString() : null;
                    throw new SmsDeliveryException($"SMSPortal did not accept the SMS: {reason ?? "unknown fault"}");
                }

                if (!send.TryGetProperty("messages", out var queued) || queued.ValueKind != JsonValueKind.Number || queued.GetInt32() < 1)
                    throw new SmsDeliveryException("SMSPortal did not queue the SMS.");
            }
            catch (JsonException ex)
            {
                throw new SmsDeliveryException("SMSPortal returned an invalid response.", ex);
            }
            catch (InvalidOperationException ex)
            {
                throw new SmsDeliveryException("SMSPortal returned an unexpected response.", ex);
            }
        }
    }

    /// <summary>SMSPortal takes the number in international form without the plus: 27821234567.</summary>
    public static string Destination(string phone) => phone.Trim().TrimStart('+');

    private static string Trim(string text) => text.Length <= 200 ? text : text[..200];
}
