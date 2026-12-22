using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.NotificationService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Notifications;

/// <summary>An admin's own SMS or email to particular people.</summary>
public class DirectMessengerTests
{
    private sealed class FakeSms(params string[] failFor) : ISmsSender
    {
        public List<(string Phone, string Text)> Sent { get; } = [];

        public Task SendAsync(string phone, string message, CancellationToken cancellationToken = default)
        {
            if (failFor.Contains(phone)) throw new SmsDeliveryException("rejected");
            Sent.Add((phone, message));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmail : IEmailSender
    {
        public bool IsConfigured => true;
        public List<(string To, string Subject, string Html, string Text)> Sent { get; } = [];

        public Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken ct = default,
            IReadOnlyDictionary<string, string>? headers = null)
        {
            Sent.Add((to, subject, htmlBody, textBody));
            return Task.CompletedTask;
        }
    }

    private static DirectMessenger Messenger(SpazaSureDbContext db, ISmsSender? sms = null, IEmailSender? email = null) =>
        new(db, sms ?? new FakeSms(), email ?? new FakeEmail(), new ConfigurationBuilder().Build(), NullLogger<DirectMessenger>.Instance);

    private static User AddUser(SpazaSureDbContext db, string role, string? phone, string? email = null, string status = "active")
    {
        var roleRow = db.Roles.Local.FirstOrDefault(r => r.Name == role) ?? db.Roles.FirstOrDefault(r => r.Name == role);
        if (roleRow is null)
        {
            roleRow = new Role { Id = Guid.NewGuid(), Name = role, IsActive = true };
            db.Roles.Add(roleRow);
        }
        var user = new User { Phone = phone, Email = email, PasswordHash = "h", Status = status, RoleId = roleRow.Id };
        db.Users.Add(user);
        return user;
    }

    [Fact]
    public void Parse_NormalisesNumbers_DropsRepeats_AndListsWhatIsntValid()
    {
        var (valid, invalid) = DirectMessenger.Parse("sms", ["082 123 4567, +27821234567", "0831112222\n12345", " "]);

        valid.Should().Equal("+27821234567", "+27831112222");
        invalid.Should().Equal("12345");
    }

    [Fact]
    public void Parse_AcceptsOnlyBareEmailAddresses()
    {
        var (valid, invalid) = DirectMessenger.Parse("email",
            ["Thabo@FreshFoods.co.za; thabo@freshfoods.co.za", "no-at-sign", "a@localhost", "Name <x@y.co.za>"]);

        valid.Should().Equal("thabo@freshfoods.co.za");
        invalid.Should().BeEquivalentTo(["no-at-sign", "a@localhost", "Name <x@y.co.za>"]);
    }

    [Fact]
    public void Personalise_UsesTheFirstName_OrThere()
    {
        DirectMessenger.Personalise("Hi {name}, your order is ready.", "Thabo Nkosi").Should().Be("Hi Thabo, your order is ready.");
        DirectMessenger.Personalise("Hi { NAME }!", null).Should().Be("Hi there!");
    }

    [Fact]
    public void Sms_StartsWithSpazaSure_UsesPlainCharacters_AndHasNoMarketingFooter()
    {
        var text = DirectMessenger.ComposeSms("Hi {name} — your delivery is on its way ✓", "Lindi");

        text.Should().Be("SpazaSure: Hi Lindi - your delivery is on its way");
        text.Should().NotContain("STOP").And.NotContain("Opt out");
        DirectMessenger.ComposeSms(new string('a', 600), null).Length.Should().Be(SmsNotifier.MaxLength);
    }

    [Fact]
    public void Email_EscapesTheMessage_AndKeepsParagraphs()
    {
        var mail = DirectMessenger.ComposeEmail("Hello {name}", "Line one\nline two\n\n<b>Second</b> paragraph", "Sipho");

        mail.Subject.Should().Be("Hello Sipho");
        mail.Html.Should().Contain("Line one<br>line two").And.Contain("&lt;b&gt;Second&lt;/b&gt;").And.NotContain("<b>Second");
        mail.Text.Should().Contain("Line one\nline two").And.Contain("The SpazaSure team");
    }

    [Fact]
    public async Task Identify_FindsTheAccount_ItsName_AndWhetherTheyOptedOut()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var customer = AddUser(db, "customer", "+27821234567");
        db.CustomerProfiles.Add(new CustomerProfile { UserId = customer.Id, FirstName = "Ayanda", LastName = "Zulu" });
        var owner = AddUser(db, "spaza_owner", "0831112222");
        owner.SmsUpdatesOffAt = DateTime.UtcNow;
        db.SpazaShops.Add(new SpazaShop { UserId = owner.Id, ShopName = "Corner", OwnerName = "Sipho Dlamini", Phone = "0831112222", Address = "1 St" });
        AddUser(db, "customer", "+27840000000", status: "deleted");
        db.SaveChanges();

        var people = await Messenger(db).IdentifyAsync("sms", ["+27821234567", "+27831112222", "+27840000000"]);

        people.Should().Equal(
            new DirectRecipient("+27821234567", "Ayanda", "customer", false),
            new DirectRecipient("+27831112222", "Sipho Dlamini", "spaza_owner", true),
            new DirectRecipient("+27840000000", null, null, false));
    }

    [Fact]
    public async Task Send_PersonalisesEachSms_AndCarriesOnPastAFailure()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var sms = new FakeSms("+27830000000");
        var recipients = new List<DirectRecipient>
        {
            new("+27821234567", "Ayanda Zulu", "customer", false),
            new("+27830000000", null, null, false),
            new("+27840000000", null, null, false),
        };

        var results = await Messenger(db, sms).SendAsync("sms", recipients, null, "Hi {name}, call us back.");

        results.Select(r => r.Sent).Should().Equal(true, false, true);
        results[1].Error.Should().NotBeNullOrEmpty();
        sms.Sent.Should().Equal(
            ("+27821234567", "SpazaSure: Hi Ayanda, call us back."),
            ("+27840000000", "SpazaSure: Hi there, call us back."));
    }

    [Fact]
    public async Task Send_EmailsEachPersonSeparately()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var email = new FakeEmail();

        await Messenger(db, email: email).SendAsync("email",
            [new("a@x.co.za", "Thabo", "supplier", false), new("b@y.co.za", null, null, false)],
            "Your account, {name}", "Hi {name}");

        email.Sent.Select(s => (s.To, s.Subject)).Should().Equal(("a@x.co.za", "Your account, Thabo"), ("b@y.co.za", "Your account, there"));
    }

    [Fact]
    public async Task Search_FindsPeopleByShopCompanyOrPhone_ButNotDeletedAccounts()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var owner = AddUser(db, "spaza_owner", "+27831112222");
        db.SpazaShops.Add(new SpazaShop { UserId = owner.Id, ShopName = "Mama's Corner", OwnerName = "Sipho", Phone = "+27831112222", Address = "1 St" });
        var supplier = AddUser(db, "supplier", "+27849998888", "sales@freshfoods.co.za");
        db.Suppliers.Add(new Supplier { UserId = supplier.Id, CompanyName = "Fresh Foods", Phone = "+27849998888" });
        AddUser(db, "customer", "+27831119999", status: "deleted");
        db.SaveChanges();

        (await Messenger(db).SearchAsync("corner")).Should().ContainSingle().Which.Name.Should().Be("Mama's Corner (Sipho)");
        (await Messenger(db).SearchAsync("FRESH")).Should().ContainSingle().Which.Email.Should().Be("sales@freshfoods.co.za");
        (await Messenger(db).SearchAsync("083 111")).Should().ContainSingle().Which.Phone.Should().Be("+27831112222");
        (await Messenger(db).SearchAsync("a")).Should().BeEmpty();
    }

    [Fact]
    public void LogMask_Phone_KeepsOnlyTheLastDigits() =>
        LogMask.Phone("+27821234567").Should().Be("***567");
}
