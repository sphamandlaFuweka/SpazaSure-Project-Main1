using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using SpazaSure.Infrastructure.Messaging;
using SpazaSure.NotificationService.Services;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Notifications;

/// <summary>SMS through SMSPortal, the South African provider, and choosing it over Africa's Talking.</summary>
public class SmsPortalSmsSenderTests
{
    private sealed class FakeSmsPortal(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private const string Accepted =
        "{\"cost\":0.3,\"remainingBalance\":99.7,\"eventId\":123,\"sample\":\"x\",\"costBreakdown\":[],\"messages\":1,\"parts\":1," +
        "\"errorReport\":{\"noNetwork\":0,\"noContents\":0,\"contentToLong\":0,\"duplicates\":0,\"optedOuts\":0,\"faults\":[]}}";

    private static (SmsPortalSmsSender Sender, FakeSmsPortal Api) Create(HttpStatusCode status, string body, string? senderId = null)
    {
        var api = new FakeSmsPortal(status, body);
        var config = ConfigHelper.Build(new Dictionary<string, string?>
        {
            ["SmsPortal:ClientId"] = "client", ["SmsPortal:ApiSecret"] = "secret", ["SmsPortal:SenderId"] = senderId,
        });
        return (new SmsPortalSmsSender(new HttpClient(api), config), api);
    }

    [Fact]
    public async Task SendsTheSms_WithBasicAuthAndTheNumberWithoutThePlus()
    {
        var (sender, api) = Create(HttpStatusCode.OK, Accepted);

        await sender.SendAsync("+27821234567", "Your SpazaSure sign-up code is 123456.");

        api.Request!.RequestUri!.ToString().Should().Be("https://rest.smsportal.com/v3/BulkMessages");
        api.Request.Headers.Authorization!.Scheme.Should().Be("Basic");
        api.Request.Headers.Authorization.Parameter.Should().Be(Convert.ToBase64String(Encoding.UTF8.GetBytes("client:secret")));
        using var body = JsonDocument.Parse(api.RequestBody!);
        var message = body.RootElement.GetProperty("messages")[0];
        message.GetProperty("destination").GetString().Should().Be("27821234567");
        message.GetProperty("content").GetString().Should().Be("Your SpazaSure sign-up code is 123456.");
        body.RootElement.TryGetProperty("sendOptions", out _).Should().BeFalse();
    }

    [Fact]
    public async Task ASenderId_IsSentWhenSet()
    {
        var (sender, api) = Create(HttpStatusCode.OK, Accepted, senderId: "SpazaSure");
        await sender.SendAsync("+27821234567", "Hi");
        using var body = JsonDocument.Parse(api.RequestBody!);
        body.RootElement.GetProperty("sendOptions").GetProperty("senderId").GetString().Should().Be("SpazaSure");
    }

    [Fact]
    public async Task AWrappedResponse_IsAlsoUnderstood()
    {
        var (sender, _) = Create(HttpStatusCode.OK, "{\"statusCode\":200,\"sendResponse\":" + Accepted + ",\"errors\":[]}");
        await sender.Invoking(s => s.SendAsync("+27821234567", "Hi")).Should().NotThrowAsync();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{\"errorMessage\":\"bad credentials\"}")]
    [InlineData(HttpStatusCode.OK, "{\"messages\":0,\"errorReport\":{\"faults\":[{\"rawDestination\":\"27\",\"errorMessage\":\"Invalid number\"}]}}")]
    [InlineData(HttpStatusCode.OK, "{\"messages\":0,\"errorReport\":{\"faults\":[]}}")]
    [InlineData(HttpStatusCode.OK, "{\"statusCode\":400,\"errors\":[{\"errorCode\":\"1\",\"errorMessage\":\"No credits\"}]}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task ARejectedSms_Throws(HttpStatusCode status, string body)
    {
        var (sender, _) = Create(status, body);
        await sender.Invoking(s => s.SendAsync("+27821234567", "Hi")).Should().ThrowAsync<SmsDeliveryException>();
    }

    [Fact]
    public void SmsPortal_IsChosen_WhenItsKeysAreSet()
    {
        var both = ConfigHelper.Build(new Dictionary<string, string?>
        {
            ["SmsPortal:ClientId"] = "c", ["SmsPortal:ApiSecret"] = "s",
            ["AfricaTalking:Username"] = "u", ["AfricaTalking:ApiKey"] = "k",
        });
        SmsProviders.SmsPortalConfigured(both).Should().BeTrue();
        SmsProviders.IsConfigured(both).Should().BeTrue();
        // A STOP reply can't reach us through SMSPortal: the app opt-out line is used
        SmsProviders.CanReply(both).Should().BeFalse();
        SmsBroadcast.Compose("Order by Friday!", SmsProviders.CanReply(both)).Should().EndWith(SmsBroadcast.PublicOptOutFooter);

        var onlyAfricasTalking = ConfigHelper.Build(new Dictionary<string, string?>
        {
            ["AfricaTalking:Username"] = "u", ["AfricaTalking:ApiKey"] = "k",
        });
        SmsProviders.SmsPortalConfigured(onlyAfricasTalking).Should().BeFalse();
        SmsProviders.CanReply(onlyAfricasTalking).Should().BeTrue();

        SmsProviders.IsConfigured(ConfigHelper.Build(new Dictionary<string, string?>())).Should().BeFalse();
    }
}
