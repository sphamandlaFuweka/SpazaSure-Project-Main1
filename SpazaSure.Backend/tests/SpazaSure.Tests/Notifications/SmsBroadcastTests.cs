using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.NotificationService.Services;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Notifications;

/// <summary>Announcement SMS only reach people who agreed to marketing, and STOP turns it off.</summary>
public class SmsBroadcastTests
{
    private static User AddUser(SpazaSureDbContext db, string role, string phone, string status = "active")
    {
        var roleRow = db.Roles.Local.FirstOrDefault(r => r.Name == role) ?? db.Roles.FirstOrDefault(r => r.Name == role);
        if (roleRow is null)
        {
            roleRow = new Role { Id = Guid.NewGuid(), Name = role, IsActive = true };
            db.Roles.Add(roleRow);
        }
        var user = new User { Phone = phone, PasswordHash = "h", Status = status, RoleId = roleRow.Id };
        db.Users.Add(user);
        return user;
    }

    private static SpazaShop AddShop(SpazaSureDbContext db, string phone, bool? marketing, string status = "active", string userStatus = "active")
    {
        var owner = AddUser(db, "spaza_owner", phone, userStatus);
        var details = marketing is null ? null : $$"""{"marketingOptIn":{{(marketing.Value ? "true" : "false")}},"interests":"stock"}""";
        var shop = new SpazaShop { UserId = owner.Id, ShopName = "Shop " + phone, OwnerName = "Owner", Phone = phone, Address = "1 St", Status = status, RegistrationDetails = details };
        db.SpazaShops.Add(shop);
        return shop;
    }

    private static User AddCustomer(SpazaSureDbContext db, string phone, bool marketing)
    {
        var user = AddUser(db, "customer", phone);
        db.CustomerProfiles.Add(new CustomerProfile { UserId = user.Id, MarketingOptIn = marketing });
        return user;
    }

    [Fact]
    public async Task OnlyPeopleWhoAgreedToMarketing_AreTexted()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        AddShop(db, "0821110001", marketing: true);
        AddShop(db, "0821110002", marketing: false);
        AddShop(db, "0821110003", marketing: null);
        AddShop(db, "0821110004", marketing: true, status: "suspended");
        AddShop(db, "0821110005", marketing: true, userStatus: "deleted");
        AddCustomer(db, "0831110001", marketing: true);
        AddCustomer(db, "0831110002", marketing: false);
        db.SaveChanges();

        var both = await SmsBroadcast.RecipientsAsync(db, ["shops", "customers"]);
        both.Select(r => r.Phone).Should().BeEquivalentTo(["+27821110001", "+27831110001"]);

        (await SmsBroadcast.RecipientsAsync(db, ["shops"])).Should().ContainSingle().Which.Audience.Should().Be("shops");
        (await SmsBroadcast.RecipientsAsync(db, ["customers"])).Should().ContainSingle().Which.Audience.Should().Be("customers");
    }

    [Fact]
    public async Task APhoneOnTwoAccounts_GetsOneSms()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        AddShop(db, "0821110001", marketing: true);
        AddCustomer(db, "082 111 0001", marketing: true);
        db.SaveChanges();

        (await SmsBroadcast.RecipientsAsync(db, ["shops", "customers"])).Should().ContainSingle();
    }

    [Fact]
    public void Text_StartsWithSpazaSure_AndSaysHowToOptOut()
    {
        SmsBroadcast.Compose("Order your stock by Friday! Open the SpazaSure app to order.")
            .Should().Be("SpazaSure: Order your stock by Friday! Open the SpazaSure app to order. Reply STOP to opt out.");
        SmsBroadcast.Compose("SpazaSure: Order by Friday.")
            .Should().Be("SpazaSure: Order by Friday. Reply STOP to opt out.");
        // From the SpazaSure sender ID nobody can reply, so the opt-out points to the public page.
        SmsBroadcast.Compose("Order by Friday.", canReply: false)
            .Should().Be($"SpazaSure: Order by Friday. {SmsBroadcast.PublicOptOutFooter}");
        // Typed in by the admin already: not added a second time
        SmsBroadcast.Compose("The app is live. Reply STOP to opt out.")
            .Should().Be("SpazaSure: The app is live. Reply STOP to opt out.");
    }

    [Fact]
    public void BroadcastText_IsLimitedTo459Characters_AndKeepsOptOutFooter()
    {
        var text = SmsBroadcast.Compose("Order by Friday. " + new string('x', 600));

        text.Length.Should().Be(SmsNotifier.MaxLength);
        text.Should().EndWith(SmsBroadcast.OptOutFooter);
    }

    [Fact]
    public void PlayStoreAnnouncement_IsTruncatedToThePortalLimitWithoutDroppingOptOutFooter()
    {
        const string message = "SpazaSure: SpazaSure is now available on Google Play Store! Download the SpazaSure app and discover a smarter way to shop. Find nearby spaza shops, explore products, access bulk-buying opportunities and use product verification and reporting features to help make informed purchasing decisions. Download here: https://play.google.com/store/apps/details?id=com.spazasure.spazasure_app Join us as we build a smarter and safer community. Opt out: SpazaSure app > Profile > Notifications.";

        var text = SmsBroadcast.Compose(message, canReply: false);

        message.Length.Should().Be(484);
        text.Length.Should().BeLessThanOrEqualTo(SmsNotifier.MaxLength);
        text.Should().Contain("Download here:");
        text.Should().EndWith(SmsBroadcast.PublicOptOutFooter);
    }

    [Fact]
    public async Task Stop_TurnsMarketingOff_ForShopsCustomersAndWebsiteSignups()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var shop = AddShop(db, "0821110001", marketing: true);
        var customer = AddCustomer(db, "0821110001", marketing: true);
        var websiteSignup = new WaitlistSignup
        {
            Email = "lead@test.com", Phone = "+27821110001", MarketingConsent = true,
        };
        db.WaitlistSignups.Add(websiteSignup);
        AddShop(db, "0821110002", marketing: true);
        db.SaveChanges();

        (await SmsBroadcast.OptOutAsync(db, "+27821110001")).Should().Be(3);

        SmsBroadcast.ShopAgreedToMarketing((await db.SpazaShops.SingleAsync(s => s.Id == shop.Id)).RegistrationDetails).Should().BeFalse();
        (await db.SpazaShops.SingleAsync(s => s.Id == shop.Id)).RegistrationDetails.Should().Contain("\"interests\":\"stock\"");
        (await db.CustomerProfiles.SingleAsync(p => p.UserId == customer.Id)).MarketingOptIn.Should().BeFalse();
        (await db.WaitlistSignups.SingleAsync(w => w.Id == websiteSignup.Id)).MarketingConsent.Should().BeFalse();
        db.AuthAuditLogs.Count(l => l.Event == "consent_marketing_withdrawn:sms_stop").Should().Be(2);
        (await SmsBroadcast.RecipientsAsync(db, ["shops", "customers"])).Should().ContainSingle().Which.Phone.Should().Be("+27821110002");
    }

    [Fact]
    public async Task WebsiteAudience_OnlyIncludesExplicitlyConsentedValidPhones()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        db.WaitlistSignups.AddRange(
            new WaitlistSignup { Email = "yes@test.com", Phone = "082 111 0001", MarketingConsent = true, Source = WaitlistSignup.WebsiteContactSource },
            new WaitlistSignup { Email = "no@test.com", Phone = "0821110002", MarketingConsent = false, Source = WaitlistSignup.WebsiteContactSource },
            new WaitlistSignup { Email = "old@test.com", Phone = "0821110003", MarketingConsent = true, Source = "old_waitlist" },
            new WaitlistSignup { Email = "bad@test.com", Phone = "123", MarketingConsent = true, Source = WaitlistSignup.WebsiteContactSource });
        await db.SaveChangesAsync();

        var recipients = await SmsBroadcast.RecipientsAsync(db, ["waitlist"]);

        recipients.Should().ContainSingle()
            .Which.Should().Match<SmsRecipient>(r => r.Phone == "+27821110001" && r.Audience == "waitlist");
    }

    [Fact]
    public void ChangingTheChoiceInSettings_IsRecordedAsConsentOrWithdrawal()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var shop = AddShop(db, "0821110001", marketing: null);
        db.SaveChanges();

        MarketingConsent.SetShop(db, shop, true, "app_settings");
        MarketingConsent.ShopAgreed(shop.RegistrationDetails).Should().BeTrue();
        MarketingConsent.SetShop(db, shop, true, "app_settings");   // no change, nothing recorded
        MarketingConsent.SetShop(db, shop, false, "app_settings");
        db.SaveChanges();

        MarketingConsent.ShopAgreed(shop.RegistrationDetails).Should().BeFalse();
        db.AuthAuditLogs.Where(l => l.UserId == shop.UserId).Select(l => l.Event).ToList()
            .Should().HaveCount(2).And.Contain(e => e.StartsWith("consent_marketing:")).And.Contain("consent_marketing_withdrawn:app_settings");
    }

    [Fact]
    public async Task Waitlist_CanBeTextedByWhatPeopleSignedUpAs()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        WaitlistSignup Signup(string interest, string phone, bool consent = true) => new()
        {
            Email = $"{Guid.NewGuid():N}@t.com", Phone = phone, Interest = interest, MarketingConsent = consent,
            Source = WaitlistSignup.WebsiteContactSource,
        };
        db.WaitlistSignups.AddRange(
            Signup("supplier", "0821110001"), Signup("supplier", "0821110002"),
            Signup("spaza_owner", "0821110003"), Signup("supplier", "0821110004", consent: false));
        await db.SaveChangesAsync();

        (await SmsBroadcast.RecipientsAsync(db, ["waitlist:supplier"])).Should().HaveCount(2)
            .And.OnlyContain(r => r.Audience == "waitlist:supplier");
        (await SmsBroadcast.RecipientsAsync(db, ["waitlist:spaza_owner"])).Should().ContainSingle();
        (await SmsBroadcast.RecipientsAsync(db, ["waitlist"])).Should().HaveCount(3);
        SmsBroadcast.IsAudience("waitlist:supplier").Should().BeTrue();
        SmsBroadcast.IsAudience("waitlist:").Should().BeFalse();
        SmsBroadcast.IsAudience("everyone").Should().BeFalse();
    }

    [Fact]
    public async Task TickedWaitlistPeople_GetTheSms_OnlyIfTheyAgreed()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        WaitlistSignup Signup(string phone, bool consent = true) => new()
        {
            Email = $"{Guid.NewGuid():N}@t.com", Phone = phone, Interest = "supplier", MarketingConsent = consent,
            Source = WaitlistSignup.WebsiteContactSource,
        };
        var a = Signup("0821120001");
        var b = Signup("0821120002", consent: false);
        var c = Signup("0821120003");
        db.WaitlistSignups.AddRange(a, b, c);
        await db.SaveChangesAsync();

        var picked = await SmsBroadcast.RecipientsAsync(db, [], [a.Id, b.Id]);

        picked.Should().ContainSingle().Which.RecipientId.Should().Be(a.Id);
    }
}
