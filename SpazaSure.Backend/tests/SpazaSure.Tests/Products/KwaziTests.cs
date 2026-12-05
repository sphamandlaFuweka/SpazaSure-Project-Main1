using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.ProductService.Controllers;
using SpazaSure.ProductService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Products;

/// <summary>Kwazi answering typed questions, and noticing when Claude needs an admin.</summary>
public class KwaziTests
{
    private static readonly EventPublisher Events = new("__nonexistent__", "x", "x");

    private sealed class FakeKwazi((KwaziReply?, string?) answer)
        : KwaziService(ConfigHelper.Build(), NullLogger<KwaziService>.Instance)
    {
        public int Calls { get; private set; }
        public override Task<(KwaziReply? Reply, string? Unavailable)> AskAsync(IReadOnlyList<KwaziTurn> conversation, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(answer);
        }
    }

    private static KwaziController Controller(KwaziService service, IMemoryCache? cache = null) =>
        new(service, cache ?? new MemoryCache(new MemoryCacheOptions()), DbContextHelper.CreateInMemoryDb(), Events)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "Test")),
                },
            },
        };

    private static JsonElement Data(IActionResult result) =>
        JsonSerializer.SerializeToElement(((ObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("data");

    private static readonly List<KwaziTurn> Question = [new("user", "Is cheap Sunlight soap fake?")];

    [Fact]
    public async Task AnAnswer_ComesBackWithItsButtons()
    {
        var kwazi = new FakeKwazi((new KwaziReply { Reply = "Check the seal and batch number.", OfferScan = true }, null));

        var data = Data(await Controller(kwazi).Ask(new KwaziRequest(Question), default));

        data.GetProperty("source").GetString().Should().Be("claude");
        data.GetProperty("reply").GetString().Should().Be("Check the seal and batch number.");
        data.GetProperty("offerScan").GetBoolean().Should().BeTrue();
        data.GetProperty("offerReport").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task WhenClaudeIsDown_TheAppIsToldToUseItsOwnAnswers()
    {
        var data = Data(await Controller(new FakeKwazi((null, ClaudeHealth.OutOfCredit))).Ask(new KwaziRequest(Question), default));

        data.GetProperty("source").GetString().Should().Be("unavailable");
        data.GetProperty("reason").GetString().Should().Be(ClaudeHealth.OutOfCredit);
    }

    [Fact]
    public async Task AnEmptyQuestion_IsRefused()
    {
        (await Controller(new FakeKwazi((null, null))).Ask(new KwaziRequest([new("user", "  ")]), default))
            .Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task EachAccount_HasADailyAllowance()
    {
        var kwazi = new FakeKwazi((new KwaziReply { Reply = "Sharp!" }, null));
        var controller = Controller(kwazi);
        for (var i = 0; i < KwaziController.MaxQuestionsPerDay; i++)
            await controller.Ask(new KwaziRequest(Question), default);

        var data = Data(await controller.Ask(new KwaziRequest(Question), default));

        data.GetProperty("reason").GetString().Should().Be("daily_limit");
        kwazi.Calls.Should().Be(KwaziController.MaxQuestionsPerDay);
    }

    [Fact]
    public void TheTranscript_KeepsRecentTurns_AndEndsWithTheQuestion()
    {
        var turns = Enumerable.Range(0, 20).SelectMany(i => new[]
        {
            new KwaziTurn("user", $"question {i}"),
            new KwaziTurn("kwazi", $"answer {i}"),
        }).Append(new KwaziTurn("user", new string('x', 2000))).ToList();

        var transcript = KwaziService.Transcript(turns)!;

        transcript.Should().NotContain("question 0");
        transcript.Should().EndWith(new string('x', KwaziService.MaxTurnLength));
        KwaziService.Transcript([new KwaziTurn("user", "hi"), new KwaziTurn("kwazi", "hello")]).Should().BeNull();
        KwaziService.Transcript([new KwaziTurn("user", "hi")]).Should().Be("hi");
    }

    [Theory]
    [InlineData("Your credit balance is too low to access the Anthropic API.", ClaudeHealth.OutOfCredit)]
    [InlineData("{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key\"}", ClaudeHealth.BadKey)]
    [InlineData("Overloaded", null)]
    public void ClaudeErrors_ThatNeedAnAdmin_AreRecognised(string message, string? expected) =>
        ClaudeHealth.Classify(new Exception(message)).Should().Be(expected);
}
