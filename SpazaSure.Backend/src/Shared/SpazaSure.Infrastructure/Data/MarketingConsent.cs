using System.Text.Json;
using System.Text.Json.Nodes;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Whether someone agreed to news and offers by SMS (direct marketing, POPIA s69). Customers keep it
/// on their profile; shop owners in the registration details they filled in. Every change is
/// recorded in the audit log with where it came from.
/// </summary>
public static class MarketingConsent
{
    /// <summary>The shop owner agreed: "marketingOptIn": true in the shop's registration details.</summary>
    public static bool ShopAgreed(string? registrationDetails)
    {
        if (string.IsNullOrWhiteSpace(registrationDetails)) return false;
        try
        {
            using var json = JsonDocument.Parse(registrationDetails);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("marketingOptIn", out var v)
                && v.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Sets the shop owner's choice, keeping the rest of the registration details. Does not save.</summary>
    public static void SetShop(SpazaSureDbContext db, SpazaShop shop, bool agreed, string source, string? ipAddress = null)
    {
        if (ShopAgreed(shop.RegistrationDetails) == agreed) return;
        JsonObject details;
        try
        {
            details = (string.IsNullOrWhiteSpace(shop.RegistrationDetails) ? null : JsonNode.Parse(shop.RegistrationDetails) as JsonObject)
                      ?? new JsonObject();
        }
        catch (JsonException) { details = new JsonObject(); }
        details["marketingOptIn"] = agreed;
        shop.RegistrationDetails = details.ToJsonString();
        Record(db, shop.UserId, agreed, source, ipAddress);
    }

    /// <summary>Sets the customer's choice. Does not save.</summary>
    public static void SetCustomer(SpazaSureDbContext db, CustomerProfile profile, bool agreed, string source, string? ipAddress = null)
    {
        if (profile.MarketingOptIn == agreed) return;
        profile.MarketingOptIn = agreed;
        Record(db, profile.UserId, agreed, source, ipAddress);
    }

    private static void Record(SpazaSureDbContext db, Guid userId, bool agreed, string source, string? ipAddress)
    {
        if (agreed)
            Consents.Record(db, userId, Consents.Marketing, ipAddress);
        else
            db.AuthAuditLogs.Add(new AuthAuditLog { UserId = userId, Event = $"consent_{Consents.Marketing}_withdrawn:{source}", IpAddress = ipAddress });
    }
}
