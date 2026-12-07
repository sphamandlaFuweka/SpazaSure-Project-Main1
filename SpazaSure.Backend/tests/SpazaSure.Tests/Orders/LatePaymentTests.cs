using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Orders;

/// <summary>A card payment that completes after its order was cancelled goes back to the shop.</summary>
public class LatePaymentTests
{
    private static (SpazaSureDbContext Db, Order Live, Order Cancelled) Create(string accountType = ShopAccountTypes.Shop)
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var role = db.Roles.First(r => r.Name == "supplier");
        var su = new User { Email = "s@t.com", Phone = "0820003100", PasswordHash = "h", RoleId = role.Id };
        var supplier = new Supplier { UserId = su.Id, CompanyName = "Bulk Co", ContactPerson = "B", Phone = "0820003100", Email = "s@t.com" };
        var shopUser = new User { Email = "sh@t.com", Phone = "0820003200", PasswordHash = "h", RoleId = role.Id };
        var shop = new SpazaShop { UserId = shopUser.Id, ShopName = "Corner", OwnerName = "A", Phone = "0820003200", Address = "1 St", AccountType = accountType };
        Order Make(string status) => new()
        {
            OrderNumber = "ORD-" + Guid.NewGuid().ToString("N")[..6], SupplierId = supplier.Id, ShopId = shop.Id, Status = status,
            PaymentMethod = "paystack", PaymentStatus = "pending", PaymentProviderReference = "ref_late", TotalAmount = 150m,
            Supplier = supplier, Shop = shop,
        };
        var live = Make("pending");
        var cancelled = Make("cancelled");
        db.AddRange(su, supplier, shopUser, shop, live, cancelled);
        db.SaveChanges();
        return (db, live, cancelled);
    }

    [Fact]
    public async Task ACancelledOrdersPayment_GoesToTheShopsWallet()
    {
        var (db, live, cancelled) = Create();
        await OrderPayments.MarkPaidAsync(db, new EventPublisher("__nonexistent__", "x", "x"), [live, cancelled], default);

        live.PaymentStatus.Should().Be("paid");
        cancelled.Status.Should().Be("cancelled");
        cancelled.PaymentStatus.Should().Be("refunded");
        (await ShopWallet.BalanceAsync(db, cancelled.ShopId)).Should().Be(150m);

        // A repeated webhook doesn't credit it twice
        cancelled.PaymentStatus = "pending";
        await OrderPayments.MarkPaidAsync(db, new EventPublisher("__nonexistent__", "x", "x"), [cancelled], default);
        (await ShopWallet.BalanceAsync(db, cancelled.ShopId)).Should().Be(150m);
    }

    [Fact]
    public async Task ABulkBuyersLatePayment_IsFlaggedForARefund()
    {
        var (db, _, cancelled) = Create(ShopAccountTypes.BulkBuyer);
        await OrderPayments.MarkPaidAsync(db, new EventPublisher("__nonexistent__", "x", "x"), [cancelled], default);

        cancelled.PaymentStatus.Should().Be("refund_needed");
        (await db.ShopWalletLedgerEntries.CountAsync()).Should().Be(0);
    }
}
