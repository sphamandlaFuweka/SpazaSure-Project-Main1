using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.AuthService.Services;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Auth;

/// <summary>Changing a password while signed in, and resetting a forgotten one by SMS.</summary>
public class AccountPasswordTests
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

    private static (AccountPasswordService Service, FakeSms Sms, SpazaSureDbContext Db, User User) Setup(string role = "spaza_owner")
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var roleRow = db.Roles.FirstOrDefault(r => r.Name == role) ?? new Role { Name = role, IsActive = true };
        if (roleRow.Id == default || !db.Roles.Any(r => r.Id == roleRow.Id)) db.Roles.Add(roleRow);
        var user = new User { Phone = "+27821234567", PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass123"), RoleId = roleRow.Id };
        db.Users.Add(user);
        db.SaveChanges();
        var sms = new FakeSms();
        var config = ConfigHelper.Build(new Dictionary<string, string?> { ["PhoneVerification:HashKey"] = new string('k', 40) });
        return (new AccountPasswordService(db, config, sms, NullLogger<AccountPasswordService>.Instance), sms, db, user);
    }

    private static RefreshToken Token(SpazaSureDbContext db, Guid userId, string raw)
    {
        var token = new RefreshToken { UserId = userId, TokenHash = JwtHelper.HashToken(raw), ExpiresAt = DateTime.UtcNow.AddDays(7) };
        db.RefreshTokens.Add(token);
        db.SaveChanges();
        return token;
    }

    [Fact]
    public async Task ChangingThePassword_KeepsThisDevice_AndSignsOutTheOthers()
    {
        var (service, _, db, user) = Setup();
        var thisPhone = Token(db, user.Id, "this-phone");
        var otherPhone = Token(db, user.Id, "other-phone");

        var result = await service.ChangeAsync(user.Id, "OldPass123", "NewPass456", "this-phone", "1.1.1.1");

        result.Success.Should().BeTrue();
        BCrypt.Net.BCrypt.Verify("NewPass456", (await db.Users.SingleAsync(u => u.Id == user.Id)).PasswordHash).Should().BeTrue();
        (await db.RefreshTokens.FindAsync(thisPhone.Id))!.RevokedAt.Should().BeNull();
        (await db.RefreshTokens.FindAsync(otherPhone.Id))!.RevokedAt.Should().NotBeNull();
        db.AuthAuditLogs.Should().Contain(a => a.Event == "password_changed");
    }

    [Theory]
    [InlineData("WrongPass1", "NewPass456", "current password")]
    [InlineData("OldPass123", "short1", "8 characters")]
    [InlineData("OldPass123", "onlyletters", "number")]
    [InlineData("OldPass123", "OldPass123", "haven't used")]
    public async Task ABadChange_IsRefused(string current, string next, string because)
    {
        var (service, _, db, user) = Setup();

        var result = await service.ChangeAsync(user.Id, current, next, null, null);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain(because);
        BCrypt.Net.BCrypt.Verify("OldPass123", (await db.Users.SingleAsync(u => u.Id == user.Id)).PasswordHash).Should().BeTrue();
    }

    [Fact]
    public async Task AForgottenPassword_IsResetWithTheSmsCode()
    {
        var (service, sms, db, user) = Setup();
        Token(db, user.Id, "old-session");

        (await service.SendResetCodeAsync("082 123 4567", "spaza_owner")).Success.Should().BeTrue();
        sms.Sent.Should().ContainSingle();
        var code = Regex.Match(sms.Sent[0].Text, @"\d{6}").Value;

        var result = await service.ResetWithCodeAsync("0821234567", code, "BrandNew789", "spaza_owner", null);

        result.Success.Should().BeTrue();
        var saved = await db.Users.SingleAsync(u => u.Id == user.Id);
        BCrypt.Net.BCrypt.Verify("BrandNew789", saved.PasswordHash).Should().BeTrue();
        db.RefreshTokens.Should().OnlyContain(t => t.RevokedAt != null);
        // The code works once only
        (await service.ResetWithCodeAsync("0821234567", code, "Another789", "spaza_owner", null)).Success.Should().BeFalse();
    }

    [Fact]
    public async Task AWrongCode_DoesNotReset_AndFiveWrongTriesUseItUp()
    {
        var (service, sms, db, user) = Setup();
        await service.SendResetCodeAsync("0821234567", "spaza_owner");
        var code = Regex.Match(sms.Sent[0].Text, @"\d{6}").Value;
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
            (await service.ResetWithCodeAsync("0821234567", wrong, "BrandNew789", "spaza_owner", null)).Success.Should().BeFalse();

        (await service.ResetWithCodeAsync("0821234567", code, "BrandNew789", "spaza_owner", null)).Success.Should().BeFalse();
        BCrypt.Net.BCrypt.Verify("OldPass123", (await db.Users.SingleAsync(u => u.Id == user.Id)).PasswordHash).Should().BeTrue();
    }

    [Fact]
    public async Task AnUnknownNumber_GetsTheSameAnswer_ButNoSms()
    {
        var (service, sms, _, _) = Setup();

        var result = await service.SendResetCodeAsync("0839999999", "spaza_owner");

        result.Success.Should().BeTrue();
        sms.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task TheShopperReset_CantBeUsedOnAShopAccount()
    {
        var (service, sms, _, _) = Setup("spaza_owner");

        await service.SendResetCodeAsync("0821234567", "customer");

        sms.Sent.Should().BeEmpty();
    }
}
