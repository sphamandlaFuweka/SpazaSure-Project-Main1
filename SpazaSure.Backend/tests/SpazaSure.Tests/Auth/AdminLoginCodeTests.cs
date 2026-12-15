using FluentAssertions;
using SpazaSure.AuthService.DTOs;
using SpazaSure.AuthService.Services;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Auth;

/// <summary>Admin sign-in needs the password and then a code emailed to the admin.</summary>
public class AdminLoginCodeTests
{
    private sealed class FakeEmail(bool configured = true) : IEmailSender
    {
        public bool IsConfigured => configured;
        public List<(string To, string Subject, string Text)> Sent { get; } = [];

        public Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken ct = default,
            IReadOnlyDictionary<string, string>? headers = null)
        {
            Sent.Add((to, subject, textBody));
            return Task.CompletedTask;
        }

        /// <summary>The 6-digit code from the last email's subject.</summary>
        public string LastCode => Sent[^1].Subject[^6..];
    }

    private static (AuthenticationService Svc, SpazaSureDbContext Db) Create(FakeEmail email)
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var admin = db.Roles.First(r => r.Name == "admin");
        db.Users.Add(new User
        {
            Email = "boss@test.com", PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password123!"),
            RoleId = admin.Id, Status = "active",
        });
        db.SaveChanges();
        return (new AuthenticationService(db, ConfigHelper.Build(), email), db);
    }

    private static LoginRequest AdminLogin(string password = "Password123!") =>
        new("boss@test.com", null, password, "admin");

    [Fact]
    public async Task TheRightPassword_EmailsACode_AndGivesNoSessionYet()
    {
        var email = new FakeEmail();
        var (svc, _) = Create(email);

        var (success, error, data, challenge) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");

        success.Should().BeTrue(error);
        data.Should().BeNull();
        challenge.Should().NotBeNull();
        challenge!.Email.Should().Be("b***@test.com");
        email.Sent.Should().ContainSingle().Which.To.Should().Be("boss@test.com");
        email.LastCode.Should().MatchRegex("^[0-9]{6}$");
        email.Sent[0].Text.Should().Contain("10.0.0.1");
    }

    [Fact]
    public async Task TheEmailedCode_SignsTheAdminIn()
    {
        var email = new FakeEmail();
        var (svc, db) = Create(email);
        var (_, _, _, challenge) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");

        var (success, error, data) = await svc.VerifyAdminLoginCodeAsync(challenge!.ChallengeId, email.LastCode, "10.0.0.1");

        success.Should().BeTrue(error);
        data!.AccessToken.Should().NotBeNullOrEmpty();
        data.Role.Should().Be("admin");
        db.Users.Single().LastLoginAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ACode_WorksOnlyOnce()
    {
        var email = new FakeEmail();
        var (svc, _) = Create(email);
        var (_, _, _, challenge) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");
        await svc.VerifyAdminLoginCodeAsync(challenge!.ChallengeId, email.LastCode, "10.0.0.1");

        var again = await svc.VerifyAdminLoginCodeAsync(challenge.ChallengeId, email.LastCode, "10.0.0.1");

        again.Success.Should().BeFalse();
        again.Error.Should().Be(AuthenticationService.InvalidCodeMessage);
    }

    [Fact]
    public async Task FiveWrongCodes_KillTheCode_EvenForTheRightOneAfter()
    {
        var email = new FakeEmail();
        var (svc, _) = Create(email);
        var (_, _, _, challenge) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");
        var wrong = email.LastCode == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
            (await svc.VerifyAdminLoginCodeAsync(challenge!.ChallengeId, wrong, "10.0.0.1")).Success.Should().BeFalse();

        var right = await svc.VerifyAdminLoginCodeAsync(challenge!.ChallengeId, email.LastCode, "10.0.0.1");
        right.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SigningInAgain_ReplacesTheEarlierCode()
    {
        var email = new FakeEmail();
        var (svc, _) = Create(email);
        var (_, _, _, first) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");
        var firstCode = email.LastCode;
        await svc.LoginAsync(AdminLogin(), "10.0.0.1");

        (await svc.VerifyAdminLoginCodeAsync(first!.ChallengeId, firstCode, "10.0.0.1")).Success.Should().BeFalse();
    }

    [Fact]
    public async Task AWrongPassword_SendsNoCode()
    {
        var email = new FakeEmail();
        var (svc, _) = Create(email);

        var (success, _, _, challenge) = await svc.LoginAsync(AdminLogin("wrong-password"), "10.0.0.1");

        success.Should().BeFalse();
        challenge.Should().BeNull();
        email.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AnExpiredCode_IsRefused()
    {
        var email = new FakeEmail();
        var (svc, db) = Create(email);
        var (_, _, _, challenge) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");
        db.OtpCodes.Single().ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        (await svc.VerifyAdminLoginCodeAsync(challenge!.ChallengeId, email.LastCode, "10.0.0.1")).Success.Should().BeFalse();
    }

    [Fact]
    public async Task SuppliersGetNoCodeStep()
    {
        var email = new FakeEmail();
        var (svc, db) = Create(email);
        await svc.RegisterAsync(new RegisterRequest("supplier", "sup@test.com", "0820000011", "Password123!",
            "S Co", "Sam", null, null, null, AcceptedPrivacyNotice: true), "10.0.0.1");
        db.Suppliers.Single().AccessApprovedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var (success, _, data, challenge) = await svc.LoginAsync(
            new LoginRequest("sup@test.com", null, "Password123!", "supplier"), "10.0.0.1");

        success.Should().BeTrue();
        challenge.Should().BeNull();
        data!.AccessToken.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task WithoutEmailSetUp_AdminsStillSignIn_SoTheyAreNeverLockedOut()
    {
        var (svc, _) = Create(new FakeEmail(configured: false));

        var (success, _, data, challenge) = await svc.LoginAsync(AdminLogin(), "10.0.0.1");

        success.Should().BeTrue();
        challenge.Should().BeNull();
        data!.AccessToken.Should().NotBeNullOrEmpty();
    }
}
