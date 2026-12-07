using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SpazaSure.DeliveryService.Controllers;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.OrderService.Controllers;
using SpazaSure.OrderService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.UserService.Controllers;
using Xunit;

namespace SpazaSure.Tests.Features;

/// <summary>
/// One student from start to finish: says where they live, has their card checked, orders from
/// the student minimum, and their order shows up in the residence's delivery run for the admin.
/// </summary>
public class StudentJourneyTests
{
    private static readonly EventPublisher Events = new("__nonexistent__", "x", "x");

    private sealed class FakeReader(DocumentReading reading)
        : DocumentReader(new ConfigurationBuilder().Build(), NullLogger<DocumentReader>.Instance)
    {
        public override Task<(DocumentReading? Reading, string? Unavailable)> ReadAsync(
            byte[] file, string fileName, string requested, CancellationToken ct = default) =>
            Task.FromResult(((DocumentReading?)reading, (string?)null));
    }

    private sealed class FakePaystack : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            string json;
            if (path.EndsWith("/split")) json = "{\"status\":true,\"data\":{\"split_code\":\"SPL_test\"}}";
            else if (path.EndsWith("/transaction/initialize"))
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                json = "{\"status\":true,\"data\":{\"authorization_url\":\"https://checkout.paystack.com/x\",\"reference\":\""
                       + body.RootElement.GetProperty("reference").GetString() + "\"}}";
            }
            else json = "{\"status\":false,\"message\":\"unexpected\"}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static ControllerContext As(Guid userId, string role) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)], "Test")),
        },
    };

    private static JsonElement Data(IActionResult result) =>
        JsonSerializer.SerializeToElement(((ObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public async Task AStudent_RegistersVerifiesOrders_AndTheOrderJoinsTheResidenceRun()
    {
        var db = new SpazaSureDbContext(new DbContextOptionsBuilder<SpazaSureDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        var customerRole = new Role { Name = "customer", IsActive = true };
        var supplierRole = new Role { Name = "supplier", IsActive = true };
        var student = new User { Phone = "0831112222", PasswordHash = "h", RoleId = customerRole.Id };
        var supplierUser = new User { Email = "wh@test.com", PasswordHash = "h", RoleId = supplierRole.Id };
        var supplier = new Supplier
        {
            UserId = supplierUser.Id, CompanyName = "Joburg Wholesale", ContactPerson = "Sipho", Phone = "0820009100", Email = "wh@test.com",
            Status = "verified", City = "Johannesburg", Province = "Gauteng", Latitude = -26.2041, Longitude = 28.0473,
            BankAccount = "1234567890", BankBranchCode = "250655", PaystackSubaccountCode = "ACCT_test",
        };
        var product = new Product { SupplierId = supplier.Id, Name = "Noodles", Sku = "ND", Price = 100m, StockQty = 100, IsAvailable = true, IsApproved = true };
        var residence = new Residence
        {
            Name = "Res A", Campus = "UJ APK", Address = "1 University Rd, Auckland Park", City = "Johannesburg", Province = "Gauteng",
            Latitude = -26.1825, Longitude = 27.9990, DeliveryDay = (int)DayOfWeek.Friday, CutoffHour = 18,
        };
        db.AddRange(customerRole, supplierRole, student, supplierUser, supplier, product, residence,
            new CustomerProfile { UserId = student.Id, FirstName = "Lerato", LastName = "Mokoena", Occupation = "student" },
            new CustomerSubscription { CustomerUserId = student.Id, PlanKey = BulkBuying.PlanKey, Status = "active", CurrentPeriodEnd = DateTime.UtcNow.AddDays(20) });
        db.SaveChanges();

        // 1. Campus, residence, room and student number
        var profile = new StudentProfileController(db, null!) { ControllerContext = As(student.Id, "customer") };
        (await profile.Save(new StudentDetailsRequest("UJ APK", "220123456", residence.Id, "Block C 12"), default))
            .Should().BeOfType<OkObjectResult>();
        var record = await db.StudentProfiles.SingleAsync();
        record.Status.Should().Be("pending");

        // 2. The student card is read and matches: approved straight away
        record.CardUrl = "/uploads/student-cards/x/card.jpg";
        db.SaveChanges();
        var card = new DocumentReading
        {
            Readable = true, MatchesRequestedType = true, HolderName = "LERATO MOKOENA", BusinessName = "UJ APK", CardNumber = "220123456",
        };
        await new DocumentChecks(db, new FakeReader(card), Events, NullLogger<DocumentChecks>.Instance).CheckStudentCardAsync(record.Id, [1], "card.jpg");
        record.Status.Should().Be("approved");
        var account = await db.SpazaShops.SingleAsync(s => s.UserId == student.Id);
        account.ResidenceId.Should().Be(residence.Id);
        account.Address.Should().Be("Block C 12, Res A, 1 University Rd, Auckland Park");

        // 3. Checkout: the student minimum (R500) and the residence run
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Paystack:SecretKey"] = "sk_test_x", ["Paystack:CallbackUrls:ShopCheckout"] = "https://app.test/checkout",
        }).Build();
        ShopOrdersController Checkout() => new(db, new OrderPaystackPaymentService(new HttpClient(new FakePaystack()), config), Events,
            new PaystackSplitPaymentService(new HttpClient(new FakePaystack()), config)) { ControllerContext = As(student.Id, "customer") };

        residence.DeliveryDay = null;
        db.SaveChanges();
        var unscheduled = Data(await Checkout().Quote(
            new QuoteOrderRequest([new PlaceOrderItemRequest(product.Id, 5, 0m)], "standard")));
        unscheduled.GetProperty("data").GetProperty("canCheckout").GetBoolean().Should().BeFalse();
        unscheduled.GetProperty("data").GetProperty("residenceDelivery").GetProperty("problem").GetString()
            .Should().Contain("no scheduled delivery day");
        (await Checkout().PlaceOrder(new PlaceOrderRequest(
            "standard", "paystack", null, [new PlaceOrderItemRequest(product.Id, 5, 0m)])))
            .Should().BeOfType<BadRequestObjectResult>();
        residence.DeliveryDay = (int)DayOfWeek.Friday;
        db.SaveChanges();

        var one = Data(await Checkout().Quote(new QuoteOrderRequest([new PlaceOrderItemRequest(product.Id, 4, 0m)], "standard")));
        one.GetProperty("data").GetProperty("canCheckout").GetBoolean().Should().BeFalse("R462.00 is under the R500 student minimum");
        var two = Data(await Checkout().Quote(new QuoteOrderRequest([new PlaceOrderItemRequest(product.Id, 5, 0m)], "standard")));
        two.GetProperty("data").GetProperty("canCheckout").GetBoolean().Should().BeTrue();
        two.GetProperty("data").GetProperty("residenceDelivery").GetProperty("residence").GetString().Should().Be("Res A");

        var placed = await Checkout().PlaceOrder(new PlaceOrderRequest("standard", "paystack", null, [new PlaceOrderItemRequest(product.Id, 5, 0m)]));
        placed.Should().BeOfType<OkObjectResult>(Data(placed).ToString());
        var order = await db.Orders.SingleAsync();
        order.ResidenceId.Should().Be(residence.Id);
        order.ResidenceDeliveryDate.Should().NotBeNull();
        ((int)order.ResidenceDeliveryDate!.Value.DayOfWeek).Should().Be((int)DayOfWeek.Friday);
        order.DeliveryAddress.Should().Contain("Res A");

        // 4. Once paid, the admin sees it in the residence's delivery run and can tell the students
        order.Status = "confirmed";
        order.PaymentStatus = "paid";
        db.SaveChanges();
        var deliveries = new DeliveriesController(db, Events);
        var runs = Data(await deliveries.Residences()).GetProperty("data");
        runs.GetArrayLength().Should().Be(1);
        runs[0].GetProperty("residence").GetString().Should().Be("Res A");
        runs[0].GetProperty("orders").GetInt32().Should().Be(1);
        (await deliveries.NotifyRun(residence.Id, order.ResidenceDeliveryDate.Value, null)).Should().BeOfType<OkObjectResult>();
    }
}
