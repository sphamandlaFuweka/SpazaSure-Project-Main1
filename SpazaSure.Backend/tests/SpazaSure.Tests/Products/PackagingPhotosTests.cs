using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.ProductService.Controllers;
using SpazaSure.ProductService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Products;

/// <summary>Several photos of one pack are taken together; older apps still send one.</summary>
public class PackagingPhotosTests
{
    private static VerifyController Controller()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var config = ConfigHelper.Build();
        return new VerifyController(
            DbContextHelper.CreateInMemoryDb(),
            new OpenFoodFactsService(new HttpClient(), cache, NullLogger<OpenFoodFactsService>.Instance),
            new PackagingVisionService(config, NullLogger<PackagingVisionService>.Instance),
            cache, config, new EventPublisher("__nonexistent__", "x", "x"))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "Test")),
                },
            },
        };
    }

    private static IFormFile Photo(string name) =>
        new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "photos", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/jpeg",
        };

    private static string? Source(IActionResult result) =>
        JsonSerializer.SerializeToElement(((ObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("data").GetProperty("source").GetString();

    [Fact]
    public async Task ThreePhotos_AreTakenTogether()
    {
        var result = await Controller().AnalyzePackaging(null, [Photo("front.jpg"), Photo("back.jpg"), Photo("batch.jpg")], null, null, default);

        // No Anthropic key in tests, so the app is told to use its own reading
        result.Should().BeOfType<OkObjectResult>();
        Source(result).Should().Be("unavailable");
    }

    [Fact]
    public async Task OneOldStylePhoto_StillWorks()
    {
        var result = await Controller().AnalyzePackaging(Photo("pack.jpg"), null, null, null, default);
        result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task NoPhotos_OrTooMany_AreRefused()
    {
        (await Controller().AnalyzePackaging(null, [], null, null, default)).Should().BeOfType<BadRequestObjectResult>();

        var tooMany = Enumerable.Range(1, VerifyController.MaxPackagingPhotos + 1).Select(i => Photo($"p{i}.jpg")).ToList();
        (await Controller().AnalyzePackaging(null, tooMany, null, null, default)).Should().BeOfType<BadRequestObjectResult>();
    }
}
