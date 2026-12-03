using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.NotificationService.Services;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Notifications;

/// <summary>Important updates are texted to people the phone push can't reach.</summary>
public class SmsNotifierTests
{
    private sealed class FakeSms : ISmsSender
    {
        public List<(string Phone, string Text)> Sent { get; } = [];
        public Task SendAsync(string phone, string message, CancellationToken cancellationToken = default)
        {
            Sent.Add((phone, message));
            return Task.CompletedTask;
        }
    }

    private static (SmsNotifier Notifier, FakeSms Sms, User User) Setup(
        bool enabled = true, string? userPhone = "082 123 4567", int dailyLimit = 300, bool smsUpdatesOff = false)
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var user = new User
        {
            Email = "s@test.com", Phone = userPhone, PasswordHash = "h", RoleId = db.Roles.First(r => r.Name == "supplier").Id,
            SmsUpdatesOffAt = smsUpdatesOff ? DateTime.UtcNow : null,
        };
        db.Users.Add(user);
        db.SaveChanges();

        var sms = new FakeSms();
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<ISmsSender>(sms)
            .BuildServiceProvider();
        var config = ConfigHelper.Build(new Dictionary<string, string?>
        {
            ["Sms:NotificationsEnabled"] = enabled ? "true" : "false",
            ["Sms:DailyLimit"] = dailyLimit.ToString(),
            ["AfricaTalking:Username"] = "spazasure",
            ["AfricaTalking:ApiKey"] = "key",
        });
        var notifier = new SmsNotifier(config, services.GetRequiredService<IServiceScopeFactory>(), NullLogger<SmsNotifier>.Instance);
        return (notifier, sms, user);
    }

    [Theory]
    [InlineData("order.delivered", true)]
    [InlineData("payout.failed", true)]
    [InlineData("compliance.rejected", true)]
    [InlineData("notification.group_buy", false)]
    [InlineData("notification.chat", false)]
    [InlineData(null, false)]
    public void OnlyImportantEvents_Qualify(string? routingKey, bool expected) =>
        SmsNotifier.Qualifies(routingKey).Should().Be(expected);

    [Fact]
    public async Task ImportantUpdate_IsTextedToTheAccountsPhone()
    {
        var (notifier, sms, user) = Setup();

        (await notifier.SendAsync("order.delivered", user.Id.ToString(), "Order delivered", "Your order SS-1042 was delivered."))
            .Should().BeTrue();

        sms.Sent.Should().ContainSingle();
        sms.Sent[0].Phone.Should().Be("+27821234567");
        sms.Sent[0].Text.Should().Be("SpazaSure: Order delivered. Your order SS-1042 was delivered.");
    }

    [Fact]
    public async Task ChatMessages_AreNotTexted()
    {
        var (notifier, sms, user) = Setup();
        (await notifier.SendAsync("notification.chat", user.Id.ToString(), "New message", "Hi")).Should().BeFalse();
        sms.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task WhenSwitchedOff_NothingIsSent()
    {
        var (notifier, sms, user) = Setup(enabled: false);
        (await notifier.SendAsync("order.delivered", user.Id.ToString(), "Order delivered", "x")).Should().BeFalse();
        sms.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task NoValidPhone_NothingIsSent()
    {
        var (notifier, sms, user) = Setup(userPhone: null);
        (await notifier.SendAsync("order.delivered", user.Id.ToString(), "Order delivered", "x")).Should().BeFalse();
        sms.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task EachPerson_GetsAtMostFiveADay()
    {
        var (notifier, sms, user) = Setup();
        for (var i = 0; i < 7; i++)
            await notifier.SendAsync("order.placed", user.Id.ToString(), "New order", $"Order {i}");
        sms.Sent.Should().HaveCount(5);
    }

    [Fact]
    public async Task TheDailyLimit_StopsAllSending()
    {
        var (notifier, sms, user) = Setup(dailyLimit: 2);
        for (var i = 0; i < 4; i++)
            await notifier.SendAsync("order.placed", user.Id.ToString(), "New order", $"Order {i}");
        sms.Sent.Should().HaveCount(2);
    }

    [Fact]
    public void Text_IsOneSms_WithoutCharactersThatShrinkIt()
    {
        var text = SmsNotifier.Compose("Business verified ✓", "Your “business” check passed — " + new string('x', 300));

        text.Length.Should().BeLessThanOrEqualTo(SmsNotifier.MaxLength);
        text.Should().StartWith("SpazaSure: Business verified. Your \"business\" check passed - ");
        text.Should().EndWith("...");
        text.Should().NotContain("✓");
    }

    [Fact]
    public async Task SomeoneWhoSwitchedOffSmsUpdates_IsNotTexted()
    {
        var (notifier, sms, user) = Setup(smsUpdatesOff: true);

        (await notifier.SendAsync("order.delivered", user.Id.ToString(), "Order delivered", "x")).Should().BeFalse();
        sms.Sent.Should().BeEmpty();
    }
}
