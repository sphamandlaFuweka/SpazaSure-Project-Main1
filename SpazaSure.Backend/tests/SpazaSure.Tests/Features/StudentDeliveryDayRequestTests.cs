using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.UserService.Controllers;
using Xunit;

namespace SpazaSure.Tests.Features;

public class StudentDeliveryDayRequestTests
{
    private static readonly EventPublisher Events = new("__nonexistent__", "x", "x");

    private static ControllerContext As(Guid userId, string role) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)], "Test")),
        },
    };

    private static (SpazaSureDbContext Db, User StudentUser, Residence Residence, StudentProfile Student) Setup()
    {
        var db = new SpazaSureDbContext(new DbContextOptionsBuilder<SpazaSureDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new User { Phone = "+27821110001", Email = "student@test.co.za", PasswordHash = "h" };
        var residence = new Residence
        {
            Name = "Res A", Campus = "UJ APK", Address = "1 University Rd", Province = "Gauteng",
            Latitude = -26.18, Longitude = 28, DeliveryDay = null,
        };
        var student = new StudentProfile
        {
            UserId = user.Id, Campus = residence.Campus, StudentNumber = "220123456",
            ResidenceId = residence.Id, Status = "approved",
        };
        db.AddRange(user, residence, student, new CustomerProfile
        {
            UserId = user.Id, FirstName = "Lerato", LastName = "Mokoena",
        });
        db.SaveChanges();
        return (db, user, residence, student);
    }

    [Fact]
    public async Task StudentRequest_IsVisibleToAdmin_AndApprovalSchedulesTheResidence()
    {
        var (db, user, residence, student) = Setup();
        var studentController = new StudentProfileController(db, null!)
        {
            ControllerContext = As(user.Id, "customer"),
        };

        var submitted = await studentController.RequestDeliveryDay(
            new CreateDeliveryDayRequest((int)DayOfWeek.Monday), default);

        submitted.Should().BeOfType<OkObjectResult>();
        var request = await db.StudentDeliveryDayRequests.SingleAsync();
        request.StudentProfileId.Should().Be(student.Id);
        request.ResidenceId.Should().Be(residence.Id);
        request.Status.Should().Be("pending");

        var adminId = Guid.NewGuid();
        db.Users.Add(new User { Id = adminId, Email = "admin@test.co.za", PasswordHash = "h" });
        await db.SaveChangesAsync();
        var admin = new AdminResidencesController(db, Events)
        {
            ControllerContext = As(adminId, "admin"),
        };
        var listed = await admin.DeliveryDayRequests("pending", default);
        listed.Should().BeOfType<OkObjectResult>();

        var result = await admin.DecideDeliveryDayRequest(
            request.Id, new DeliveryDayRequestDecision(true, null), default);

        result.Should().BeOfType<OkObjectResult>();
        (await db.Residences.SingleAsync()).DeliveryDay.Should().Be((int)DayOfWeek.Monday);
        (await db.StudentDeliveryDayRequests.SingleAsync()).Status.Should().Be("approved");
    }

    [Fact]
    public async Task StudentCannotCreateDuplicatePendingRequest_OrRequestWhenDayIsScheduled()
    {
        var (db, user, residence, _) = Setup();
        var controller = new StudentProfileController(db, null!)
        {
            ControllerContext = As(user.Id, "customer"),
        };

        (await controller.RequestDeliveryDay(new CreateDeliveryDayRequest((int)DayOfWeek.Friday), default))
            .Should().BeOfType<OkObjectResult>();
        (await controller.RequestDeliveryDay(new CreateDeliveryDayRequest((int)DayOfWeek.Saturday), default))
            .Should().BeOfType<ConflictObjectResult>();

        var pending = await db.StudentDeliveryDayRequests.SingleAsync();
        pending.Status = "declined";
        residence.DeliveryDay = (int)DayOfWeek.Friday;
        await db.SaveChangesAsync();
        (await controller.RequestDeliveryDay(new CreateDeliveryDayRequest((int)DayOfWeek.Saturday), default))
            .Should().BeOfType<ConflictObjectResult>();
    }

    [Fact]
    public async Task DeclineNeedsAReason_AndLeavesResidenceUnscheduled()
    {
        var (db, user, _, _) = Setup();
        var controller = new StudentProfileController(db, null!)
        {
            ControllerContext = As(user.Id, "customer"),
        };
        await controller.RequestDeliveryDay(new CreateDeliveryDayRequest((int)DayOfWeek.Tuesday), default);
        var request = await db.StudentDeliveryDayRequests.SingleAsync();

        var adminId = Guid.NewGuid();
        db.Users.Add(new User { Id = adminId, Email = "admin@test.co.za", PasswordHash = "h" });
        await db.SaveChangesAsync();
        var admin = new AdminResidencesController(db, Events)
        {
            ControllerContext = As(adminId, "admin"),
        };

        (await admin.DecideDeliveryDayRequest(
            request.Id, new DeliveryDayRequestDecision(false, "No available driver"), default))
            .Should().BeOfType<OkObjectResult>();
        (await db.StudentDeliveryDayRequests.SingleAsync()).Status.Should().Be("declined");
        (await db.Residences.SingleAsync()).DeliveryDay.Should().BeNull();
    }
}
