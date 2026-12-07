using FluentAssertions;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.OrderService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Orders;

/// <summary>Suppliers are reminded, and admins alerted, about orders left waiting.</summary>
public class UnacceptedOrdersTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    private static (SpazaSure.Infrastructure.Data.SpazaSureDbContext Db, Supplier Supplier, SpazaShop Shop) Create()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var role = db.Roles.First(r => r.Name == "supplier");
        var user = new User { Email = "s@test.com", Phone = "0820001100", PasswordHash = "h", RoleId = role.Id };
        var supplier = new Supplier { UserId = user.Id, CompanyName = "Bulk Co", ContactPerson = "Bob", Phone = "0820001100", Email = "s@test.com" };
        var shopUser = new User { Email = "sh@test.com", Phone = "0820001200", PasswordHash = "h", RoleId = role.Id };
        var shop = new SpazaShop { UserId = shopUser.Id, ShopName = "Corner", OwnerName = "A", Phone = "0820001200", Address = "1 St" };
        db.AddRange(user, supplier, shopUser, shop);
        db.SaveChanges();
        return (db, supplier, shop);
    }

    private static Order Add(SpazaSure.Infrastructure.Data.SpazaSureDbContext db, Supplier s, SpazaShop shop, double hoursAgo,
        string status = "pending", string method = "wallet", string payment = "paid")
    {
        var o = new Order
        {
            OrderNumber = "ORD-" + Guid.NewGuid().ToString("N")[..6], SupplierId = s.Id, ShopId = shop.Id, Status = status,
            PaymentMethod = method, PaymentStatus = payment, TotalAmount = 100m, CreatedAt = Now.AddHours(-hoursAgo),
        };
        db.Orders.Add(o);
        db.SaveChanges();
        return o;
    }

    [Fact]
    public async Task RemindsAfter12Hours_AlertsAfter24_OnlyOnce()
    {
        var (db, supplier, shop) = Create();
        var fresh = Add(db, supplier, shop, 2);
        var waiting = Add(db, supplier, shop, 13);
        var late = Add(db, supplier, shop, 30);
        var unpaidCard = Add(db, supplier, shop, 30, method: "paystack", payment: "pending");
        var accepted = Add(db, supplier, shop, 30, status: "processing");
        var old = Add(db, supplier, shop, 24 * 10);
        var events = new EventPublisher("__nonexistent__", "x", "x");

        (await UnacceptedOrders.RunOnceAsync(db, events, Now)).Should().BeGreaterThan(0);

        db.ChangeTracker.Clear();
        Reload(db, fresh).AcceptReminderSentAt.Should().BeNull();
        Reload(db, waiting).AcceptReminderSentAt.Should().Be(Now);
        Reload(db, waiting).AcceptLateAlertAt.Should().BeNull();
        Reload(db, late).AcceptLateAlertAt.Should().Be(Now);
        Reload(db, unpaidCard).AcceptReminderSentAt.Should().BeNull();
        Reload(db, accepted).AcceptReminderSentAt.Should().BeNull();
        Reload(db, old).AcceptReminderSentAt.Should().BeNull();

        // A second run sends nothing new
        (await UnacceptedOrders.RunOnceAsync(db, events, Now.AddMinutes(30))).Should().Be(0);
    }

    private static Order Reload(SpazaSure.Infrastructure.Data.SpazaSureDbContext db, Order o) => db.Orders.Single(x => x.Id == o.Id);
}
