using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.ProductService.Controllers;
using SpazaSure.ProductService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using SpazaSure.UserService.Controllers;
using Xunit;

namespace SpazaSure.Tests.Products;

/// <summary>Every check is kept, and admins can look through them.</summary>
public class ScanHistoryTests
{
    private static ControllerContext As(Guid userId, string role) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)], "Test")),
        },
    };

    [Fact]
    public async Task APackagingCheck_IsKept_WithWhoAndHow()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var config = ConfigHelper.Build();
        var shopper = Guid.NewGuid();
        var controller = new VerifyController(db,
            new OpenFoodFactsService(new HttpClient(), cache, NullLogger<OpenFoodFactsService>.Instance),
            new PackagingVisionService(config, NullLogger<PackagingVisionService>.Instance),
            cache, config, new EventPublisher("__nonexistent__", "x", "x"))
        { ControllerContext = As(shopper, "customer") };
        IFormFile Photo(string n) => new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "photos", n)
        { Headers = new HeaderDictionary(), ContentType = "image/jpeg" };

        await controller.AnalyzePackaging(null, [Photo("a.jpg"), Photo("b.jpg"), Photo("c.jpg")], null, "6001234567890", default);

        var record = await db.ScanRecords.SingleAsync();
        record.UserId.Should().Be(shopper);
        record.Role.Should().Be("customer");
        record.Method.Should().Be("packaging");
        record.Code.Should().Be("6001234567890");
        // No Anthropic key in tests: kept as a check that couldn't run
        record.Verdict.Should().Be("check_unavailable");
    }

    [Fact]
    public async Task Admins_SeeScansForAPeriod_FilteredAndSummarised()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var day = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        void Add(string method, string? product, string risk, string role, DateTime at)
        {
            var r = new ScanRecord { Method = method, ProductName = product, RiskLevel = risk, Role = role, Code = "600" };
            db.ScanRecords.Add(r);
            db.SaveChanges();
            r.CreatedAt = at;
            db.SaveChanges();
        }
        Add("code", "Sunlight Soap", "low", "customer", day);
        Add("code", "Sunlight Soap", "high", "spaza_owner", day.AddHours(1));
        Add("packaging", "Cooking Oil 2L", "medium", "customer", day.AddHours(2));
        Add("code", "Old scan", "low", "customer", day.AddDays(-40));

        var controller = new AdminScansController(db);
        var all = Data(await controller.List(day.AddDays(-1), day.AddDays(1), ct: default));
        all.GetProperty("total").GetInt32().Should().Be(3);
        all.GetProperty("summary").GetProperty("scans").GetInt32().Should().Be(3);
        var top = all.GetProperty("summary").GetProperty("topProducts")[0];
        top.GetProperty("name").GetString().Should().Be("Sunlight Soap");
        top.GetProperty("count").GetInt32().Should().Be(2);
        top.GetProperty("highRisk").GetInt32().Should().Be(1);

        var high = Data(await controller.List(day.AddDays(-1), day.AddDays(1), risk: "high", ct: default));
        high.GetProperty("total").GetInt32().Should().Be(1);
        // The summary keeps covering the whole period while a filter is on
        high.GetProperty("summary").GetProperty("scans").GetInt32().Should().Be(3);

        var search = Data(await controller.List(null, null, search: "oil", ct: default));
        search.GetProperty("total").GetInt32().Should().Be(1);
    }

    private static JsonElement Data(IActionResult result) =>
        JsonSerializer.SerializeToElement(((ObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("data");
}
