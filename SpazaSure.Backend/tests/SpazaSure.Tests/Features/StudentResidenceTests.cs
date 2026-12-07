using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Features;

/// <summary>Students order to their residence, on its delivery day, after their card is checked.</summary>
public class StudentResidenceTests
{
    private static Residence Res(int day = (int)DayOfWeek.Friday, int cutoff = 18) => new()
    {
        Name = "Res A", Campus = "University of Johannesburg", Address = "1 University Rd, Auckland Park",
        City = "Johannesburg", Province = "Gauteng", Latitude = -26.18, Longitude = 28.0, DeliveryDay = day, CutoffHour = cutoff,
    };

    // 3 Dec 2026 is a Thursday. Times are UTC; SA is UTC+2.
    [Theory]
    [InlineData("2026-12-02T10:00:00Z", "2026-12-04")] // Wednesday: this Friday
    [InlineData("2026-12-03T15:59:00Z", "2026-12-04")] // Thursday 17:59 SA: just before the cut-off
    [InlineData("2026-12-03T16:00:00Z", "2026-12-11")] // Thursday 18:00 SA: next Friday
    [InlineData("2026-12-04T08:00:00Z", "2026-12-11")] // on the delivery day itself
    public void OrdersJoinTheNextRunWhoseCutoffHasntPassed(string now, string expected) =>
        StudentResidences.NextDeliveryDate(Res(), DateTime.Parse(now).ToUniversalTime())
            .Should().Be(DateOnly.Parse(expected));

    [Fact]
    public void CutoffIsTheDayBefore() =>
        StudentResidences.CutoffText(Res(), new DateOnly(2026, 12, 4)).Should().Be("Thursday 18:00");

    [Fact]
    public void UnscheduledResidence_HasNoNextDeliveryDate()
    {
        var residence = Res();
        residence.DeliveryDay = null;

        StudentResidences.NextDeliveryDate(residence, DateTime.UtcNow).Should().BeNull();
    }

    private static (SpazaSureDbContext Db, User User, Residence Residence, StudentProfile Student) Setup(string status = "approved")
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var role = db.Roles.Local.FirstOrDefault(r => r.Name == "customer") ?? db.Roles.FirstOrDefault(r => r.Name == "customer");
        if (role is null) db.Roles.Add(role = new Role { Id = Guid.NewGuid(), Name = "customer", IsActive = true });
        var user = new User { Phone = "+27821110001", PasswordHash = "h", RoleId = role.Id };
        var residence = Res();
        db.AddRange(user, residence, new CustomerProfile { UserId = user.Id, FirstName = "Lerato", LastName = "Mokoena" });
        var student = new StudentProfile
        {
            UserId = user.Id, Campus = residence.Campus, StudentNumber = "220123456", ResidenceId = residence.Id,
            Room = "Block C 12", Status = status, CardUrl = "/uploads/student-cards/x/card.jpg",
        };
        db.StudentProfiles.Add(student);
        db.SaveChanges();
        return (db, user, residence, student);
    }

    [Fact]
    public async Task AnApprovedStudent_GetsABuyerAccountAtTheirResidence()
    {
        var (db, user, residence, student) = Setup();

        await StudentResidences.ApplyAsync(db, student);
        await db.SaveChangesAsync();

        var account = await db.SpazaShops.SingleAsync(s => s.UserId == user.Id);
        account.AccountType.Should().Be(ShopAccountTypes.BulkBuyer);
        account.ResidenceId.Should().Be(residence.Id);
        account.Address.Should().Be("Block C 12, Res A, 1 University Rd, Auckland Park");
        account.ShopName.Should().Be("Lerato Mokoena");
        account.Latitude.Should().Be(residence.Latitude);
    }

    [Fact]
    public async Task ARejectedStudent_LosesTheResidenceDelivery()
    {
        var (db, user, _, student) = Setup();
        await StudentResidences.ApplyAsync(db, student);
        await db.SaveChangesAsync();

        student.Status = "rejected";
        await StudentResidences.ApplyAsync(db, student);
        await db.SaveChangesAsync();

        (await db.SpazaShops.SingleAsync(s => s.UserId == user.Id)).ResidenceId.Should().BeNull();
    }

    [Fact]
    public void Students_HaveTheirOwnMinimumOrder()
    {
        var rules = new PlatformRules { MinOrderAmount = 500m, BulkBuyerMinOrderAmount = 1000m, StudentMinOrderAmount = 500m };
        BulkBuying.MinOrderAmount(new SpazaShop { AccountType = ShopAccountTypes.Shop }, rules).Should().Be(500m);
        BulkBuying.MinOrderAmount(new SpazaShop { AccountType = ShopAccountTypes.BulkBuyer }, rules).Should().Be(1000m);
        BulkBuying.MinOrderAmount(new SpazaShop { AccountType = ShopAccountTypes.BulkBuyer, ResidenceId = Guid.NewGuid() }, rules).Should().Be(500m);
    }

    // ── The student card ───────────────────────────────────────────────────

    private static DocumentProfile CardProfile() =>
        new("student_card", "student card", ["Lerato Mokoena"], ["University of Johannesburg"], CardNumber: "220123456");

    private static DocumentReading Card(string number = "220 123 456", string institution = "UNIVERSITY OF JOHANNESBURG") => new()
    {
        Readable = true, MatchesRequestedType = true, HolderName = "L MOKOENA", BusinessName = institution, CardNumber = number,
    };

    [Fact]
    public void AMatchingCard_Passes() =>
        DocumentRules.Evaluate(Card(), CardProfile(), new DateOnly(2026, 12, 3), null).Status.Should().Be("passed");

    [Fact]
    public void SomeoneElsesStudentNumber_Fails() =>
        DocumentRules.Evaluate(Card("219999999"), CardProfile(), new DateOnly(2026, 12, 3), null).Status.Should().Be("failed");

    [Fact]
    public void AnotherUniversity_IsForAnAdminToLookAt() =>
        DocumentRules.Evaluate(Card(institution: "University of Pretoria"), CardProfile(), new DateOnly(2026, 12, 3), null)
            .Status.Should().Be("warning");

    private sealed class FakeReader(DocumentReading? reading)
        : DocumentReader(new ConfigurationBuilder().Build(), NullLogger<DocumentReader>.Instance)
    {
        public override Task<(DocumentReading? Reading, string? Unavailable)> ReadAsync(
            byte[] file, string fileName, string requested, CancellationToken ct = default) =>
            Task.FromResult(reading is null ? ((DocumentReading?)null, (string?)"off") : (reading, null));
    }

    [Fact]
    public async Task AClearCard_ApprovesTheStudentAutomatically()
    {
        var (db, user, residence, student) = Setup(status: "pending");
        var checks = new DocumentChecks(db, new FakeReader(Card()), new EventPublisher("__nonexistent__", "x", "x"), NullLogger<DocumentChecks>.Instance);

        await checks.CheckStudentCardAsync(student.Id, [1], "card.jpg");

        student.Status.Should().Be("approved");
        student.CheckStatus.Should().Be("passed");
        (await db.SpazaShops.SingleAsync(s => s.UserId == user.Id)).ResidenceId.Should().Be(residence.Id);
    }

    [Fact]
    public async Task AnUnclearCard_WaitsForAnAdmin()
    {
        var (db, _, _, student) = Setup(status: "pending");
        var checks = new DocumentChecks(db, new FakeReader(Card(institution: "University of Pretoria")),
            new EventPublisher("__nonexistent__", "x", "x"), NullLogger<DocumentChecks>.Instance);

        await checks.CheckStudentCardAsync(student.Id, [1], "card.jpg");

        student.Status.Should().Be("pending");
        student.CheckStatus.Should().Be("warning");
    }
}
