using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.OrderService.Controllers;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Orders;

/// <summary>The admin dashboard's orders figures for a chosen period.</summary>
public class AdminOrdersPeriodTests
{
    [Fact]
    public async Task TheSummary_CountsOnlyOrdersInThePeriod()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var role = db.Roles.First(r => r.Name == "supplier");
        var user = new User { Email = "p@test.com", Phone = "0820002100", PasswordHash = "h", RoleId = role.Id };
        var supplier = new Supplier { UserId = user.Id, CompanyName = "Period Co", ContactPerson = "Ana", Phone = "0820002100", Email = "p@test.com" };
        var shopUser = new User { Email = "ps@test.com", Phone = "0820002200", PasswordHash = "h", RoleId = role.Id };
        var shop = new SpazaShop { UserId = shopUser.Id, ShopName = "Period Spaza", OwnerName = "Thabo", Phone = "0820002200", Address = "3 Test St" };
        db.AddRange(user, supplier, shopUser, shop);
        db.SaveChanges();

        void Add(string status, decimal total, decimal fee, DateTime at)
        {
            var order = new Order
            {
                SupplierId = supplier.Id, ShopId = shop.Id, OrderNumber = "SPZ-" + Guid.NewGuid().ToString("N")[..8],
                Status = status, Subtotal = total, TotalAmount = total, PlatformCommission = fee, PaymentMethod = "wallet", PaymentStatus = "paid",
            };
            db.Orders.Add(order);
            db.SaveChanges();
            order.CreatedAt = at;
            db.SaveChanges();
        }
        var start = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        Add("delivered", 1000m, 100m, start.AddDays(2));
        Add("pending", 500m, 50m, start.AddDays(10));
        Add("delivered", 9999m, 999m, start.AddDays(-3));   // before the period
        Add("delivered", 8888m, 888m, start.AddDays(31));   // after it

        var result = await new AdminOrdersController(db, new EventPublisher("__nonexistent__", "x", "x"))
            .List(1, 20, null, null, start, start.AddDays(30));

        var summary = JsonSerializer.SerializeToElement(((ObjectResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("data").GetProperty("summary");
        summary.GetProperty("totalOrders").GetInt32().Should().Be(2);
        summary.GetProperty("pendingCount").GetInt32().Should().Be(1);
        summary.GetProperty("deliveredRevenue").GetDecimal().Should().Be(1000m);
        summary.GetProperty("totalPlatformFees").GetDecimal().Should().Be(150m);
    }
}
