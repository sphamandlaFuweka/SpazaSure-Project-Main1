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
}
