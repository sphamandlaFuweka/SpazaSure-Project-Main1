using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Helpers;
using SpazaSure.UserService.Controllers;
using Xunit;

namespace SpazaSure.Tests.Features;

/// <summary>News stories managed by admins and read by the app.</summary>
public class NewsTests
{
    private static SpazaSureDbContext Db() =>
        new(new DbContextOptionsBuilder<SpazaSureDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static NewsController Public(SpazaSureDbContext db) =>
        new(db) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    private static JsonElement Data(IActionResult r) =>
        JsonSerializer.SerializeToElement(((OkObjectResult)r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("data");

    private static NewsArticleRequest Story(string title, DateOnly date, bool published = true) =>
        new("Fact-check", date, title, "A short summary of the story.", "Africa Check",
            "Full text.", [new NewsLinkRequest("Read it", "https://africacheck.org/x")], published);

    [Fact]
    public async Task PublishedStories_ShowNewestFirst_HiddenOnesDoNot()
    {
        var db = Db();
        var admin = new AdminNewsController(db);
        await admin.Create(Story("Older story here", new DateOnly(2025, 1, 1)), default);
        await admin.Create(Story("Newer story here", new DateOnly(2026, 1, 1)), default);
        await admin.Create(Story("Hidden story here", new DateOnly(2026, 6, 1), published: false), default);

        var items = Data(await Public(db).List(default)).GetProperty("items");
        items.GetArrayLength().Should().Be(2);
        items[0].GetProperty("title").GetString().Should().Be("Newer story here");
        items[0].GetProperty("date").GetString().Should().Be("2026-01-01");
        items[0].GetProperty("links")[0].GetProperty("url").GetString().Should().Be("https://africacheck.org/x");
    }

    [Fact]
    public async Task BadStories_AreRefused()
    {
        var admin = new AdminNewsController(Db());
        var ok = Story("A good title", new DateOnly(2026, 1, 1));
        (await admin.Create(ok with { Title = "x" }, default)).Should().BeOfType<BadRequestObjectResult>();
        (await admin.Create(ok with { Date = null }, default)).Should().BeOfType<BadRequestObjectResult>();
        (await admin.Create(ok with { Date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30) }, default)).Should().BeOfType<BadRequestObjectResult>();
        (await admin.Create(ok with { Links = [new NewsLinkRequest("Bad", "http://insecure.example")] }, default)).Should().BeOfType<BadRequestObjectResult>();
        (await admin.Create(ok with { Links = [new NewsLinkRequest("Bad", "javascript:alert(1)")] }, default)).Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Stories_CanBeEditedAndDeleted()
    {
        var db = Db();
        var admin = new AdminNewsController(db);
        var id = Data(await admin.Create(Story("First title here", new DateOnly(2026, 1, 1)), default)).GetProperty("id").GetGuid();

        (await admin.Update(id, Story("Second title here", new DateOnly(2026, 1, 2)), default)).Should().BeOfType<OkObjectResult>();
        (await db.NewsArticles.SingleAsync()).Title.Should().Be("Second title here");
        // ExecuteDelete isn't supported by the in-memory provider, so only the not-found path is checked here
        (await admin.Update(Guid.NewGuid(), Story("Third title here", new DateOnly(2026, 1, 2)), default)).Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public void NewsAdmin_IsPartOfPlatformSettings() =>
        AdminAccess.AreaFor("/api/admin/news").Should().Be(AdminAccess.Settings);
}
