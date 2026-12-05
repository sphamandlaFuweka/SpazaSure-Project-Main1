using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using SpazaSure.Infrastructure.Data;

namespace SpazaSure.ProductService.Services;

/// <summary>One line of a Kwazi conversation: "user" or "kwazi".</summary>
public sealed record KwaziTurn(string Role, string Text);

/// <summary>Kwazi's answer, plus which buttons the app should offer under it.</summary>
public sealed class KwaziReply
{
    public string Reply { get; set; } = "";
    public bool OfferReport { get; set; }
    public bool OfferScan { get; set; }
}

/// <summary>
/// Kwazi, SpazaSure's authenticity guide, answering whatever people type: spotting fake or
/// unsafe products, using the scanner, reporting a product or shop, and how SpazaSure works.
/// Replies in the person's language. Returns null with a reason when Claude isn't available,
/// so the app falls back to its built-in answers.
/// </summary>
public class KwaziService(IConfiguration config, ILogger<KwaziService> logger)
{
    private const string Model = "claude-sonnet-5-5";
    public const int MaxTurns = 12;
    public const int MaxTurnLength = 800;

    private const string Instructions = """
        You are Kwazi, the friendly authenticity guide inside SpazaSure, a South African app that
        helps people avoid counterfeit, expired and unsafe products bought at spaza shops, and helps
        spaza shops buy stock from verified suppliers.

        Talk like a helpful, down-to-earth South African: warm, plain and short (2 to 5 sentences,
        or a short list). A little local flavour is fine ("Sharp!", "Eish", "Yebo"). Reply in the
        language the person writes in: English, isiZulu, isiXhosa, Sesotho, Setswana, Afrikaans
        or any other.

        What you help with:
        - how to tell if food, drinks, cosmetics, medicine or cleaning products might be fake,
          tampered with or expired (seal, print quality, spelling, batch number, expiry date,
          manufacturer details, price far below normal)
        - using SpazaSure: scanning a barcode or QR code, photographing the packaging for a check,
          verifying a shop, reporting a product or shop (it can be anonymous), rewards, orders
        - what to do with a suspicious product: don't eat or use it, keep the packaging and
          receipt, report it in the app

        Rules:
        - You can't see the product. Never say a specific product is genuine or fake; tell them
          what to check and suggest scanning it or photographing the pack in the app.
        - Never invent facts about brands, recalls, prices or shops. If you don't know, say so.
        - If someone may be poisoned or unwell after eating, drinking or using something, tell
          them to get medical help now: call 112 from a cellphone or 10177 for an ambulance, or
          the Poison Information Helpline on 0861 555 777. Keep the product and packaging.
        - Stay on these topics. For anything else, say kindly that you only help with product
          safety and SpazaSure.
        - Don't ask for ID numbers, passwords, bank or card details.

        offerReport: true when they describe a suspicious product, shop or seller, or ask how to
        report. offerScan: true when scanning or photographing the product would help.
        """;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Dictionary<string, JsonElement> Schema = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new Dictionary<string, object>
        {
            ["reply"] = new { type = "string", description = "Kwazi's answer, plain text, no markdown" },
            ["offerReport"] = new { type = "boolean" },
            ["offerScan"] = new { type = "boolean" },
        }),
        ["required"] = JsonSerializer.SerializeToElement(new[] { "reply", "offerReport", "offerScan" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    private string? ApiKey =>
        config["Anthropic:ApiKey"] is { Length: > 0 } key ? key : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

    public bool Enabled => !string.IsNullOrWhiteSpace(ApiKey);

    public virtual async Task<(KwaziReply? Reply, string? Unavailable)> AskAsync(
        IReadOnlyList<KwaziTurn> conversation, CancellationToken ct = default)
    {
        if (!Enabled) return (null, "not_configured");
        var transcript = Transcript(conversation);
        if (transcript is null) return (null, "empty");

        try
        {
            var client = new AnthropicClient { ApiKey = ApiKey, Timeout = TimeSpan.FromSeconds(45) };
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = Model,
                MaxTokens = 1024,
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.Low,
                    Format = new BetaJsonOutputFormat { Schema = Schema },
                },
                System = Instructions,
                Messages = [new BetaUserMessageParam { Content = transcript }],
            }, ct);
            ClaudeHealth.RecordSuccess();
            logger.LogInformation("Kwazi answered: input tokens {Input}, output tokens {Output}",
                response.Usage.InputTokens, response.Usage.OutputTokens);

            if (response.StopReason == "refusal") return (null, "declined");
            var json = string.Concat(response.Content.Select(b => b.TryPickText(out var t) ? t.Text : null).Where(t => t is not null));
            var reply = JsonSerializer.Deserialize<KwaziReply>(json, JsonOptions);
            return reply is null || string.IsNullOrWhiteSpace(reply.Reply) ? (null, "unreadable") : (reply, null);
        }
        catch (AnthropicRateLimitException ex)
        {
            logger.LogWarning(ex, "Kwazi rate limited");
            return (null, "busy");
        }
        catch (AnthropicApiException ex)
        {
            logger.LogError(ex, "Kwazi failed");
            return (null, ClaudeHealth.Record(ex) ?? "error");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Kwazi could not answer");
            return (null, "error");
        }
    }

    /// <summary>
    /// The last few turns as one message (the newest last), each cut to a safe length. Null when
    /// the person hasn't asked anything.
    /// </summary>
    public static string? Transcript(IReadOnlyList<KwaziTurn> conversation)
    {
        var turns = conversation
            .Where(t => !string.IsNullOrWhiteSpace(t.Text))
            .TakeLast(MaxTurns)
            .Select(t => (User: !string.Equals(t.Role, "kwazi", StringComparison.OrdinalIgnoreCase),
                          Text: t.Text.Trim().Length > MaxTurnLength ? t.Text.Trim()[..MaxTurnLength] : t.Text.Trim()))
            .ToList();
        if (turns.Count == 0 || !turns[^1].User) return null;

        if (turns.Count == 1) return turns[0].Text;
        var sb = new StringBuilder("The conversation so far:\n\n");
        foreach (var (user, text) in turns.Take(turns.Count - 1))
            sb.Append(user ? "Person: " : "Kwazi: ").Append(text).Append("\n\n");
        sb.Append("Answer the person's latest message:\n\n").Append(turns[^1].Text);
        return sb.ToString();
    }
}
