using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace SpazaSure.Infrastructure.Messaging;

/// <summary>Sends one SMS. Throws SmsDeliveryException when it isn't accepted.</summary>
public interface ISmsSender
{
    Task SendAsync(string phone, string message, CancellationToken cancellationToken = default);
}

public sealed class SmsDeliveryException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// SMS through Africa's Talking (AfricaTalking:Username, :ApiKey, optional :SenderId). Used for
/// sign-up codes (AuthService) and important updates to users without push (NotificationService).
/// </summary>
public class AfricaTalkingSmsSender(HttpClient httpClient, IConfiguration config) : ISmsSender
{
    private const string MessagingEndpoint = "https://api.africastalking.com/version1/messaging";
    // An Africa's Talking sandbox app (username "sandbox") only answers on the sandbox host, and its
    // messages appear in the sandbox simulator instead of reaching a phone.
    private const string SandboxMessagingEndpoint = "https://api.sandbox.africastalking.com/version1/messaging";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(config["AfricaTalking:Username"]) && !string.IsNullOrWhiteSpace(config["AfricaTalking:ApiKey"]);

    public async Task SendAsync(
        string phone, string message, CancellationToken cancellationToken = default)
    {
        var sandbox = string.Equals(config["AfricaTalking:Username"], "sandbox", StringComparison.OrdinalIgnoreCase);
        using var request = new HttpRequestMessage(HttpMethod.Post, sandbox ? SandboxMessagingEndpoint : MessagingEndpoint);
        request.Headers.Add("apiKey", config["AfricaTalking:ApiKey"]);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var fields = new Dictionary<string, string>
        {
            ["username"] = config["AfricaTalking:Username"]!,
            ["to"] = phone,
            ["message"] = message
        };
        var senderId = config["AfricaTalking:SenderId"];
        if (!string.IsNullOrWhiteSpace(senderId)) fields["from"] = senderId;
        request.Content = new FormUrlEncodedContent(fields);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new SmsDeliveryException("Africa's Talking request failed.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SmsDeliveryException("Africa's Talking request timed out.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new SmsDeliveryException($"Africa's Talking returned HTTP {(int)response.StatusCode}.");

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var recipients = document.RootElement
                    .GetProperty("SMSMessageData")
                    .GetProperty("Recipients");

                if (recipients.ValueKind != JsonValueKind.Array || recipients.GetArrayLength() != 1)
                    throw new SmsDeliveryException("Africa's Talking returned an unexpected recipient response.");

                var statusElement = recipients[0].GetProperty("statusCode");
                var status = statusElement.ValueKind switch
                {
                    JsonValueKind.String => statusElement.GetString(),
                    JsonValueKind.Number => statusElement.GetRawText(),
                    _ => null
                };
                if (status is not ("100" or "101" or "102"))
                    throw new SmsDeliveryException("Africa's Talking did not accept the verification SMS.");
            }
            catch (JsonException ex)
            {
                throw new SmsDeliveryException("Africa's Talking returned an invalid response.", ex);
            }
            catch (KeyNotFoundException ex)
            {
                throw new SmsDeliveryException("Africa's Talking returned an incomplete response.", ex);
            }
            catch (InvalidOperationException ex)
            {
                throw new SmsDeliveryException("Africa's Talking returned an unexpected response.", ex);
            }
        }
    }
}
