using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.NotificationService.Controllers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Notifications;

/// <summary>People choose which kinds of notification reach their phone.</summary>
public class NotificationPreferencesTests
{
    [Theory]
    [InlineData("group_buy", "deals", true)]
    [InlineData("order", "orders", true)]
    [InlineData("delivery", "orders", true)]
    [InlineData("system", "news", true)]
    [InlineData("order", "deals", false)]
    [InlineData("account", "account", false)]   // account and safety can't be muted
    [InlineData("product", "account", false)]   // recalls always get through
    [InlineData("something_new", "news", false)]
    public void OnlyTheMutedKind_IsHeldBack(string type, string muted, bool expected) =>
        NotificationCategories.IsMuted(muted, type).Should().Be(expected);

    [Fact]
    public void Saving_KeepsOnlyKindsThatCanBeMuted()
    {
        NotificationCategories.Format(["news", "deals", "account", "nonsense", "DEALS"]).Should().Be("deals,news");
        NotificationCategories.Format([]).Should().BeNull();
    }

    [Fact]
    public async Task TheChoice_IsSavedOnTheAccount()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var user = new User { Phone = "+27821234567", PasswordHash = "h", RoleId = db.Roles.First().Id };
        db.Users.Add(user);
        db.SaveChanges();
        var controller = new NotificationPreferencesController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "Test")),
                },
            },
        };

        (await controller.Set(new NotificationPreferencesRequest(["news", "account"]), default)).Should().BeOfType<OkObjectResult>();

        (await db.Users.SingleAsync(u => u.Id == user.Id)).MutedNotificationTypes.Should().Be("news");
        var data = JsonSerializer.SerializeToElement(((ObjectResult)await controller.Get(default)).Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("data").GetProperty("categories");
        var byKey = data.EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!, c => c.GetProperty("on").GetBoolean());
        byKey["news"].Should().BeFalse();
        byKey["orders"].Should().BeTrue();
        byKey["account"].Should().BeTrue();
    }

    // Times are UTC; South Africa is UTC+2, so 20:00 UTC is 22:00 SA time
    [Theory]
    [InlineData("21:00-06:00", 20, 0, true)]    // 22:00 SA: inside an overnight window
    [InlineData("21:00-06:00", 3, 0, true)]     // 05:00 SA
    [InlineData("21:00-06:00", 4, 0, false)]    // 06:00 SA: window has ended
    [InlineData("21:00-06:00", 12, 0, false)]   // 14:00 SA
    [InlineData("12:00-14:00", 11, 0, true)]    // 13:00 SA: inside a daytime window
    [InlineData(null, 20, 0, false)]            // off
    [InlineData("rubbish", 20, 0, false)]
    public void QuietHours_FollowSouthAfricanTime(string? quiet, int utcHour, int utcMinute, bool expected) =>
        NotificationCategories.InQuietHours(quiet, new DateTime(2026, 12, 6, utcHour, utcMinute, 0, DateTimeKind.Utc))
            .Should().Be(expected);

    [Fact]
    public void DuringQuietHours_AccountAndSafetyStillGetThrough()
    {
        var night = new DateTime(2026, 12, 6, 20, 0, 0, DateTimeKind.Utc);
        NotificationCategories.HeldForQuietHours("21:00-06:00", "group_buy", night).Should().BeTrue();
        NotificationCategories.HeldForQuietHours("21:00-06:00", "something_new", night).Should().BeTrue();
        NotificationCategories.HeldForQuietHours("21:00-06:00", "account", night).Should().BeFalse();
        NotificationCategories.HeldForQuietHours("21:00-06:00", "product", night).Should().BeFalse();
    }

    [Fact]
    public async Task QuietHours_AreSaved_AndBadTimesRefused()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var user = new User { Phone = "+27821234500", PasswordHash = "h", RoleId = db.Roles.First().Id };
        db.Users.Add(user);
        db.SaveChanges();
        var controller = new NotificationPreferencesController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "Test")),
                },
            },
        };

        (await controller.Set(new NotificationPreferencesRequest(null, true, "22:00", "05:30"), default)).Should().BeOfType<OkObjectResult>();
        (await db.Users.SingleAsync(u => u.Id == user.Id)).QuietHours.Should().Be("22:00-05:30");

        (await controller.Set(new NotificationPreferencesRequest(null, true, "25:00", "05:30"), default)).Should().BeOfType<BadRequestObjectResult>();

        (await controller.Set(new NotificationPreferencesRequest(null, false), default)).Should().BeOfType<OkObjectResult>();
        (await db.Users.SingleAsync(u => u.Id == user.Id)).QuietHours.Should().BeNull();
    }
}
