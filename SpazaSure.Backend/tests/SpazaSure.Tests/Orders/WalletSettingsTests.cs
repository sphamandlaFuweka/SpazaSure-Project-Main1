using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.OrderService.Controllers;
using SpazaSure.OrderService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.UserService.Controllers;
using SpazaSure.UserService.Services;
using Xunit;

namespace SpazaSure.Tests.Orders;

/// <summary>Wallet settings (PIN, daily limit, password for large withdrawals, alerts, linked bank) and statements.</summary>
public class WalletSettingsTests
{
    private const string Password = "Secret#123";

    private sealed record Fixture(
        SpazaSureDbContext Db, User User, SpazaShop Shop, Product Product,
        ShopWalletController Wallet, ShopWalletSettingsController Settings, ShopOrdersController Checkout,
        StatementController Statements);

    private static Fixture Create()
    {
        var options = new DbContextOptionsBuilder<SpazaSureDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SpazaSureDbContext(options);
        var ownerRole = new Role { Name = "spaza_owner", IsActive = true };
        var supplierRole = new Role { Name = "supplier", IsActive = true };
        db.Roles.AddRange(ownerRole, supplierRole);
        var user = new User { Email = "pin@test.com", Phone = "0820007100", PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password), RoleId = ownerRole.Id };
        var shop = new SpazaShop { UserId = user.Id, ShopName = "Pin Spaza", OwnerName = "Thandi", Phone = "0820007100", Address = "7 Test St", ShopCode = "SS1234" };
        var supplierUser = new User { Email = "sup2@test.com", Phone = "0820008100", PasswordHash = "h", RoleId = supplierRole.Id };
        var supplier = new Supplier { UserId = supplierUser.Id, CompanyName = "Bulk Co", ContactPerson = "Sipho", Phone = "0820008100", Email = "sup2@test.com", CommissionRate = 5m, Status = "verified" };
        var product = new Product { SupplierId = supplier.Id, Name = "Maize meal 10kg", Sku = "MM10", Price = 100m, StockQty = 50, IsAvailable = true, IsApproved = true };
        db.AddRange(user, shop, supplierUser, supplier, product);
        db.PlatformSettings.Add(new PlatformSetting { Key = PlatformSettingsStore.MinOrderAmountKey, Value = "0" });
        db.SaveChanges();

        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "Test"))
        };
        http.Request.Path = "/api/shop/wallet/statement/link";
        var context = new ControllerContext { HttpContext = http };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Secret"] = "test-secret" }).Build();
        var events = new EventPublisher("__nonexistent__", "x", "x");
        return new Fixture(db, user, shop, product,
            new ShopWalletController(db, new PaystackPaymentService(new HttpClient(), config), events) { ControllerContext = context },
            new ShopWalletSettingsController(db, events) { ControllerContext = context },
            new ShopOrdersController(db, new OrderPaystackPaymentService(new HttpClient(), config), events,
                new SpazaSure.OrderService.Services.PaystackSplitPaymentService(new HttpClient(), config)) { ControllerContext = context },
            new StatementController(db, new StatementLinks(config)) { ControllerContext = context });
    }

    private static JsonElement Data(IActionResult result) =>
        JsonSerializer.SerializeToElement(((OkObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("data");

    private static string Message(IActionResult result) =>
        JsonSerializer.SerializeToElement(((ObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("message").GetString()!;

    private static async Task TopUp(Fixture f, decimal amount)
    {
        var topUp = new ShopWalletTransaction { ShopId = f.Shop.Id, Amount = amount, Method = "eft", Status = "approved", ApprovedAt = DateTime.UtcNow };
        f.Db.ShopWalletTransactions.Add(topUp);
        await ShopWallet.SyncTopUpAsync(f.Db, topUp);
        await f.Db.SaveChangesAsync();
    }

    private static WalletWithdrawalRequest Withdraw(decimal amount, string? pin = null, string? password = null) =>
        new(amount, "FNB", "Thandi Spaza", "62012345678", "250655", pin, password);

    [Theory]
    [InlineData("12")]
    [InlineData("1234567")]
    [InlineData("12a4")]
    [InlineData("1111")]
    [InlineData("1234")]
    [InlineData("4321")]
    public void WeakOrMalformedPins_AreRefused(string pin) => WalletGuard.PinProblem(pin).Should().NotBeNull();

    [Fact]
    public void PinHash_MatchesOnlyTheSamePin()
    {
        var hash = WalletGuard.HashPin("2580");
        WalletGuard.PinMatches(hash, "2580").Should().BeTrue();
        WalletGuard.PinMatches(hash, "2581").Should().BeFalse();
        hash.Should().NotContain("2580");
    }

    [Fact]
    public async Task SettingAPin_NeedsThePassword_ThenWithdrawalsNeedThePin()
    {
        var f = Create();
        await TopUp(f, 1000m);

        (await f.Settings.SetPin(new WalletPinRequest("2580", null, "wrong"), default)).Should().BeOfType<BadRequestObjectResult>();
        Data(await f.Settings.SetPin(new WalletPinRequest("2580", null, Password), default)).GetProperty("pinSet").GetBoolean().Should().BeTrue();

        var noPin = await f.Wallet.RequestWithdrawal(Withdraw(100m));
        noPin.Should().BeOfType<BadRequestObjectResult>();
        Message(noPin).Should().Contain("PIN");
        (await f.Wallet.RequestWithdrawal(Withdraw(100m, "9999"))).Should().BeOfType<BadRequestObjectResult>();
        (await f.Wallet.RequestWithdrawal(Withdraw(100m, "2580"))).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task FiveWrongPins_LockWithdrawals()
    {
        var f = Create();
        await TopUp(f, 1000m);
        await f.Settings.SetPin(new WalletPinRequest("2580", null, Password), default);

        for (var i = 0; i < WalletGuard.MaxPinAttempts; i++)
            await f.Wallet.RequestWithdrawal(Withdraw(100m, "0000"));

        var locked = await f.Wallet.RequestWithdrawal(Withdraw(100m, "2580"));
        locked.Should().BeOfType<BadRequestObjectResult>();
        Message(locked).Should().Contain("Too many wrong PINs");
    }

    [Fact]
    public async Task ChangingThePin_NeedsTheOldPinOrPassword()
    {
        var f = Create();
        await f.Settings.SetPin(new WalletPinRequest("2580", null, Password), default);

        (await f.Settings.SetPin(new WalletPinRequest("3691", "1470", null), default)).Should().BeOfType<BadRequestObjectResult>();
        (await f.Settings.SetPin(new WalletPinRequest("3691", "2580", null), default)).Should().BeOfType<OkObjectResult>();
        (await f.Settings.RemovePin(new WalletPasswordRequest("nope"), default)).Should().BeOfType<BadRequestObjectResult>();
        Data(await f.Settings.RemovePin(new WalletPasswordRequest(Password), default)).GetProperty("pinSet").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task DailyLimit_StopsWithdrawalsAndWalletOrdersOverIt()
    {
        var f = Create();
        await TopUp(f, 2000m);
        (await f.Settings.SetDailyLimit(new WalletDailyLimitRequest(300m, null), default)).Should().BeOfType<OkObjectResult>();

        (await f.Wallet.RequestWithdrawal(Withdraw(200m))).Should().BeOfType<OkObjectResult>();
        var over = await f.Wallet.RequestWithdrawal(Withdraw(150m));
        over.Should().BeOfType<BadRequestObjectResult>();
        Message(over).Should().Contain("use R100"); // what is left today

        var order = new PlaceOrderRequest("pickup", ShopWallet.PaymentMethod, null, [new PlaceOrderItemRequest(f.Product.Id, 2, f.Product.Price)]);
        (await f.Checkout.PlaceOrder(order)).Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task RaisingTheLimit_NeedsThePin_LoweringDoesNot()
    {
        var f = Create();
        await f.Settings.SetPin(new WalletPinRequest("2580", null, Password), default);
        await f.Settings.SetDailyLimit(new WalletDailyLimitRequest(500m, null), default);

        (await f.Settings.SetDailyLimit(new WalletDailyLimitRequest(200m, null), default)).Should().BeOfType<OkObjectResult>();
        (await f.Settings.SetDailyLimit(new WalletDailyLimitRequest(900m, null), default)).Should().BeOfType<BadRequestObjectResult>();
        (await f.Settings.SetDailyLimit(new WalletDailyLimitRequest(null, null), default)).Should().BeOfType<BadRequestObjectResult>();
        Data(await f.Settings.SetDailyLimit(new WalletDailyLimitRequest(null, "2580"), default))
            .GetProperty("dailyLimit").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task LargeWithdrawals_NeedThePassword_WhenTurnedOn()
    {
        var f = Create();
        await TopUp(f, 5000m);
        await f.Settings.SetLargeWithdrawalCheck(new WalletToggleRequest(true, null), default);

        (await f.Wallet.RequestWithdrawal(Withdraw(500m))).Should().BeOfType<OkObjectResult>();
        (await f.Wallet.RequestWithdrawal(Withdraw(1500m))).Should().BeOfType<BadRequestObjectResult>();
        (await f.Wallet.RequestWithdrawal(Withdraw(1500m, password: Password))).Should().BeOfType<OkObjectResult>();
        (await f.Settings.SetLargeWithdrawalCheck(new WalletToggleRequest(false, null), default)).Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Alerts_ToggleThePaymentsNotifications()
    {
        var f = Create();
        Data(await f.Settings.SetAlerts(new WalletToggleRequest(false, null), default)).GetProperty("alertsOn").GetBoolean().Should().BeFalse();
        (await f.Db.Users.SingleAsync(u => u.Id == f.User.Id)).MutedNotificationTypes.Should().Contain("payments");
        Data(await f.Settings.SetAlerts(new WalletToggleRequest(true, null), default)).GetProperty("alertsOn").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Withdrawal_WithoutBankDetails_UsesTheLinkedBank()
    {
        var f = Create();
        await TopUp(f, 1000m);
        f.Db.BillingProfiles.Add(new BillingProfile { UserId = f.User.Id, BankName = "Capitec", AccountHolder = "Thandi", AccountNumber = "1234567890", BranchCode = "470010" });
        await f.Db.SaveChangesAsync();

        Data(await f.Settings.Get(default)).GetProperty("linkedBank").GetProperty("accountNumberEnding").GetString().Should().Be("7890");
        (await f.Wallet.RequestWithdrawal(new WalletWithdrawalRequest(100m, null, null, null, null))).Should().BeOfType<OkObjectResult>();
        (await f.Db.ShopWalletTransactions.SingleAsync(t => t.Type == ShopWallet.Withdrawal)).AccountNumber.Should().Be("1234567890");
    }

    [Fact]
    public async Task Statement_LinkIsSigned_AndThePdfHasTheOrders()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var f = Create();
        await TopUp(f, 1000m);
        var order = new PlaceOrderRequest("pickup", ShopWallet.PaymentMethod, null, [new PlaceOrderItemRequest(f.Product.Id, 2, f.Product.Price)]);
        (await f.Checkout.PlaceOrder(order)).Should().BeOfType<OkObjectResult>();

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));
        var path = Data(await f.Statements.Link(today.AddDays(-30), today)).GetProperty("path").GetString()!;
        path.Should().StartWith($"/shop/wallet/statement/pdf/{f.Shop.Id}?");
        var q = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://x" + path).Query);

        var pdf = await f.Statements.Pdf(f.Shop.Id, today.AddDays(-30), today, long.Parse(q["exp"]!), q["sig"], default);
        ((FileContentResult)pdf).FileContents.Length.Should().BeGreaterThan(1000);
        // A link can't be reused for another period or with a made-up signature
        (await f.Statements.Pdf(f.Shop.Id, today.AddDays(-365), today, long.Parse(q["exp"]!), q["sig"], default))
            .Should().BeOfType<UnauthorizedObjectResult>();

        var statement = await AccountStatementPdf.LoadAsync(f.Db, f.Shop.Id, today.AddDays(-30), today);
        statement.Orders.Should().HaveCount(1);
        statement.ClosingBalance.Should().Be(1000m - statement.Orders[0].Total);
    }

    [Fact]
    public void Statement_PeriodsAreChecked()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));
        StatementController.PeriodProblem(today, today.AddDays(-1)).Should().NotBeNull();
        StatementController.PeriodProblem(today.AddDays(-800), today).Should().NotBeNull();
        StatementController.PeriodProblem(today.AddDays(-30), today).Should().BeNull();
    }
}
