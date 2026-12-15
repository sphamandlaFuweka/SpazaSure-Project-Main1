using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.NotificationService.Services;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Notifications;

/// <summary>Push to Huawei phones without Google services, through Huawei Push Kit.</summary>
public class HuaweiPushSenderTests
{
    /// <summary>Answers Huawei's sign-in, then the queued push answers in order.</summary>
    private sealed class FakeHuawei(params (HttpStatusCode Status, string Body)[] pushAnswers) : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode, string)> _answers = new(pushAnswers);
        public int SignIns { get; private set; }
        public List<(HttpRequestMessage Request, string Body)> Pushes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (request.RequestUri!.Host == "oauth-login.cloud.huawei.com")
            {
                SignIns++;
                body.Should().Contain("grant_type=client_credentials").And.Contain("client_id=app123")
                    .And.Contain("client_secret=secret");
                return Json(HttpStatusCode.OK, $"{{\"access_token\":\"at{SignIns}\",\"expires_in\":3600,\"token_type\":\"Bearer\"}}");
            }
            Pushes.Add((request, body));
            var (status, answer) = _answers.Dequeue();
            return Json(status, answer);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static HuaweiPushSender Create(FakeHuawei api, string? appId = "app123", string? secret = "secret") =>
        new(new HttpClient(api), ConfigHelper.Build(new Dictionary<string, string?>
        {
            ["Huawei:AppId"] = appId,
            ["Huawei:ClientSecret"] = secret,
        }), NullLogger<HuaweiPushSender>.Instance);

    private static readonly Dictionary<string, string> Data = new()
    {
        ["type"] = "order", ["referenceId"] = "o1", ["notificationId"] = "n1",
    };

    private const string Ok = "{\"code\":\"80000000\",\"msg\":\"Success\",\"requestId\":\"r\"}";

    [Fact]
    public async Task SendsTheNotification_WithTheTapDataAndChannel()
    {
        var api = new FakeHuawei((HttpStatusCode.OK, Ok));
        var result = await Create(api).SendAsync(["tokenA", "tokenB"], "New order", "R120 from Thabo", Data, "spazasure_alerts_v2");

        result.Delivered.Should().Be(2);
        result.DeadTokens.Should().BeEmpty();
        var (request, body) = api.Pushes.Single();
        request.RequestUri!.ToString().Should().Be("https://push-api.cloud.huawei.com/v1/app123/messages:send");
        request.Headers.Authorization!.ToString().Should().Be("Bearer at1");

        using var json = JsonDocument.Parse(body);
        var message = json.RootElement.GetProperty("message");
        message.GetProperty("token").EnumerateArray().Select(t => t.GetString()).Should().Equal("tokenA", "tokenB");
        var notification = message.GetProperty("android").GetProperty("notification");
        notification.GetProperty("title").GetString().Should().Be("New order");
        notification.GetProperty("body").GetString().Should().Be("R120 from Thabo");
        notification.GetProperty("channel_id").GetString().Should().Be("spazasure_alerts_v2");
        notification.GetProperty("click_action").GetProperty("type").GetInt32().Should().Be(3);
        // Huawei takes the tap data as a JSON string
        JsonSerializer.Deserialize<Dictionary<string, string>>(message.GetProperty("data").GetString()!)
            .Should().BeEquivalentTo(Data);
    }

    [Fact]
    public async Task SignsInOnce_AndReusesTheAccessToken()
    {
        var api = new FakeHuawei((HttpStatusCode.OK, Ok), (HttpStatusCode.OK, Ok));
        var sender = Create(api);
        await sender.SendAsync(["tokenA"], "a", "b", Data, "c");
        await sender.SendAsync(["tokenA"], "a", "b", Data, "c");
        api.SignIns.Should().Be(1);
    }

    [Fact]
    public async Task AnExpiredAccessToken_IsRenewedAndTheSendRetried()
    {
        var api = new FakeHuawei(
            (HttpStatusCode.Unauthorized, "{\"code\":\"80200003\",\"msg\":\"OAuth token expired.\"}"),
            (HttpStatusCode.OK, Ok));
        var result = await Create(api).SendAsync(["tokenA"], "a", "b", Data, "c");

        result.Delivered.Should().Be(1);
        api.SignIns.Should().Be(2);
        api.Pushes[1].Request.Headers.Authorization!.Parameter.Should().Be("at2");
    }

    [Fact]
    public async Task PartlyDelivered_ReturnsTheTokensHuaweiSaysAreGone()
    {
        var api = new FakeHuawei((HttpStatusCode.OK,
            "{\"code\":\"80100000\",\"msg\":\"{\\\"success\\\":1,\\\"failure\\\":1,\\\"illegal_tokens\\\":[\\\"tokenB\\\"]}\"}"));
        var result = await Create(api).SendAsync(["tokenA", "tokenB"], "a", "b", Data, "c");

        result.Delivered.Should().Be(1);
        result.DeadTokens.Should().Equal("tokenB");
    }

    [Fact]
    public async Task AllTokensInvalid_AreAllReturnedAsGone()
    {
        var api = new FakeHuawei((HttpStatusCode.OK, "{\"code\":\"80300007\",\"msg\":\"All the tokens are invalid\"}"));
        var result = await Create(api).SendAsync(["tokenA", "tokenB"], "a", "b", Data, "c");

        result.Delivered.Should().Be(0);
        result.DeadTokens.Should().Equal("tokenA", "tokenB");
    }

    [Fact]
    public async Task OtherFailures_ReachNobody_AndForgetNoTokens()
    {
        var api = new FakeHuawei((HttpStatusCode.InternalServerError, "oops"));
        var result = await Create(api).SendAsync(["tokenA"], "a", "b", Data, "c");

        result.Delivered.Should().Be(0);
        result.DeadTokens.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, "secret")]
    [InlineData("app123", null)]
    public async Task WithoutCredentials_HuaweiPushIsOff(string? appId, string? secret)
    {
        var api = new FakeHuawei();
        var sender = Create(api, appId, secret);

        sender.Enabled.Should().BeFalse();
        (await sender.SendAsync(["tokenA"], "a", "b", Data, "c")).Delivered.Should().Be(0);
        api.SignIns.Should().Be(0);
    }
}
