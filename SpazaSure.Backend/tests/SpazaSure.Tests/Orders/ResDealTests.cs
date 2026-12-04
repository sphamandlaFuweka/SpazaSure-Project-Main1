using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.OrderService.Controllers;
using SpazaSure.OrderService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;
using Xunit;

namespace SpazaSure.Tests.Orders;

/// <summary>
/// Res deals: group buys for the verified students of one residence. Students can take a single
/// item and pay a small flat delivery fee; nobody else can see or join them.
/// </summary>
public class ResDealTests
{
    private static readonly EventPublisher Events = new("__nonexistent__", "x", "x");
    private static readonly DeliveryPricingService Pricing = new(Options.Create(new DeliveryPricingOptions()));

    private sealed record Fixture(SpazaSureDbContext Db, User Admin, Supplier Supplier, Product Product, Residence Residence, Residence OtherResidence);

    private static ControllerContext As(Guid userId, string? role = null) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                role is null
                    ? [new Claim(ClaimTypes.NameIdentifier, userId.ToString())]
                    : [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)], "Test")),
        },
    };

    private static ShopGroupBuyController Buyer(SpazaSureDbContext db, Guid userId, string? role) =>
        new(db, NullLogger<ShopGroupBuyController>.Instance, Pricing,
            new OrderPaystackPaymentService(new HttpClient(), new ConfigurationBuilder().Build()), Events)
        { ControllerContext = As(userId, role) };

    private static Fixture Setup()
    {
        var options = new DbContextOptionsBuilder<SpazaSureDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SpazaSureDbContext(options);
        var supplierRole = new Role { Name = "supplier", IsActive = true };
        var adminRole = new Role { Name = "admin", IsActive = true };
        db.Roles.AddRange(supplierRole, adminRole, new Role { Name = "spaza_owner", IsActive = true }, new Role { Name = "customer", IsActive = true });
        var supplierUser = new User { Email = "sup@test.com", PasswordHash = "h", RoleId = supplierRole.Id };
        var admin = new User { Email = "admin@test.com", PasswordHash = "h", RoleId = adminRole.Id };
        var supplier = new Supplier
        {
            UserId = supplierUser.Id, CompanyName = "Snack Co", ContactPerson = "Sipho", Phone = "0821000000", Email = "sup@test.com",
            City = "Johannesburg", Latitude = -26.2041, Longitude = 28.0473, Status = "verified",
        };
        var product = new Product
        {
            SupplierId = supplier.Id, Name = "Noodles 5-pack", Sku = "ND5", Price = 40m,
            StockQty = 500, MinOrderQty = 6, IsApproved = true, IsAvailable = true,
        };
        var residence = new Residence { Name = "Res A", Campus = "UJ APK", Address = "1 Univ Rd", Province = "Gauteng", City = "Johannesburg", Latitude = -26.1825, Longitude = 27.9990 };
        var other = new Residence { Name = "Res B", Campus = "UJ APK", Address = "2 Univ Rd", Province = "Gauteng", City = "Johannesburg", Latitude = -26.1830, Longitude = 28.0000 };
        db.AddRange(supplierUser, admin, supplier, product, residence, other,
            new PlatformSetting { Key = PlatformSettingsStore.MinOrderAmountKey, Value = "500" },
            new PlatformSetting { Key = PlatformSettingsStore.ResDealMinStudentsKey, Value = "3" },
            new PlatformSetting { Key = PlatformSettingsStore.ResDealDeliveryFeeKey, Value = "10" });
        db.SaveChanges();
        return new Fixture(db, admin, supplier, product, residence, other);
    }

    private static async Task<GroupBuy> CreateResDeal(Fixture f, Guid? residenceId = null, decimal radiusKm = 30m)
    {
        var result = await new AdminGroupBuyController(f.Db, Events) { ControllerContext = As(f.Admin.Id) }
            .Create(new NewGroupBuyRequest("Noodle week", null, 7, [new NewGroupBuyProduct(f.Product.Id, 30, 20)],
                SupplierId: f.Supplier.Id, AreaRadiusKm: radiusKm, ResidenceId: residenceId ?? f.Residence.Id));
        result.Should().BeOfType<OkObjectResult>();
        var id = f.Db.GroupBuys.Single().Id;
        (await new AdminGroupBuyController(f.Db, Events) { ControllerContext = As(f.Admin.Id) }.Publish(id))
            .Should().BeOfType<OkObjectResult>();
        return f.Db.GroupBuys.Include(g => g.Products).Single();
    }

    /// <summary>A verified student's buyer account at the residence, with a refund balance to pay from.</summary>
    private static SpazaShop AddStudent(Fixture f, Residence? residence)
    {
        var user = new User { Phone = "08300" + f.Db.Users.Count().ToString("D5"), PasswordHash = "h", RoleId = f.Db.Roles.First(r => r.Name == "customer").Id };
        var account = new SpazaShop
        {
            UserId = user.Id, AccountType = ShopAccountTypes.BulkBuyer, ShopName = "Student", OwnerName = "Student", Phone = user.Phone,
            Address = residence?.Address ?? "Somewhere", Latitude = residence?.Latitude ?? -26.18, Longitude = residence?.Longitude ?? 28.0,
            ResidenceId = residence?.Id,
        };
        f.Db.AddRange(user, account);
        f.Db.ShopWalletLedgerEntries.Add(new ShopWalletLedgerEntry
        {
            ShopId = account.Id, Amount = 1_000m, Type = ShopWallet.Entry.TopUp, SourceId = Guid.NewGuid(), Description = "Refund",
        });
        f.Db.SaveChanges();
        return account;
    }

    private static JoinGroupBuyRequest JoinWith(GroupBuy deal, int quantity) => new()
    {
        Items = [new JoinGroupBuyItemRequest { GroupBuyProductId = deal.Products.Single().Id, Quantity = quantity }],
        PaymentMethod = "wallet",
    };

    [Fact]
    public void ResDeals_HaveStudentTerms()
    {
        var rules = new PlatformRules { GroupBuyMinShops = 3, MinOrderAmount = 500m, ResDealMinStudents = 5, ResDealDeliveryFee = 10m };
        DealTerms.For(new GroupBuy(), rules).Should().Be(new DealTerms(GroupBuyPayments.MinPerShop, 3, 500m, null, false));
        DealTerms.For(new GroupBuy { ResidenceId = Guid.NewGuid() }, rules).Should().Be(new DealTerms(1, 5, 0m, 10m, true));
    }

    [Fact]
    public async Task AStudent_JoinsWithOneItem_AndPaysTheFlatDeliveryFee()
    {
        var f = Setup();
        var deal = await CreateResDeal(f);
        var student = AddStudent(f, f.Residence);

        (await Buyer(f.Db, student.UserId, "customer").Join(deal.Id, JoinWith(deal, 1))).Should().BeOfType<OkObjectResult>();

        var participant = f.Db.GroupBuyParticipants.Single(p => p.ShopId == student.Id);
        participant.Status.Should().Be("joined");
        participant.DeliveryFee.Should().Be(10m);
        participant.AmountPaid.Should().Be(participant.Items.Sum(i => i.ShopUnitPrice * i.Quantity) + 10m);
    }

    [Fact]
    public async Task StudentsOfAnotherResidence_CantSeeOrJoin()
    {
        var f = Setup();
        var deal = await CreateResDeal(f);
        var outsider = AddStudent(f, f.OtherResidence);
        var buyer = Buyer(f.Db, outsider.UserId, "customer");

        (await buyer.Join(deal.Id, JoinWith(deal, 1))).Should().BeOfType<NotFoundObjectResult>();
        var list = (OkObjectResult)await buyer.List();
        ((System.Collections.IEnumerable)((ApiResponse<object>)list.Value!).Data!).Cast<object>().Should().BeEmpty();
    }

    [Fact]
    public async Task Shops_DontSeeResDeals()
    {
        var f = Setup();
        await CreateResDeal(f);
        var shopUser = new User { Phone = "0820000999", PasswordHash = "h", RoleId = f.Db.Roles.First(r => r.Name == "spaza_owner").Id };
        f.Db.AddRange(shopUser, new SpazaShop
        {
            UserId = shopUser.Id, ShopName = "Corner Spaza", OwnerName = "Owner", Phone = shopUser.Phone, Address = "3 Main Rd",
            Latitude = -26.19, Longitude = 28.01, OnboardingFeePaid = true,
        });
        f.Db.SaveChanges();

        var list = (OkObjectResult)await Buyer(f.Db, shopUser.Id, null).List();
        ((System.Collections.IEnumerable)((ApiResponse<object>)list.Value!).Data!).Cast<object>().Should().BeEmpty();
    }

    [Fact]
    public async Task StudentsWithoutAResidence_AreAskedToVerify()
    {
        var f = Setup();
        var deal = await CreateResDeal(f);
        var unverified = AddStudent(f, null);

        var result = await Buyer(f.Db, unverified.UserId, "customer").Join(deal.Id, JoinWith(deal, 1));
        result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task AResidenceOutsideTheDealArea_IsRefused()
    {
        var f = Setup();
        var far = new Residence { Name = "Res Far", Campus = "UCT", Address = "Cape Town", Province = "Western Cape", Latitude = -33.95, Longitude = 18.46 };
        f.Db.Residences.Add(far);
        f.Db.SaveChanges();

        var result = await new AdminGroupBuyController(f.Db, Events) { ControllerContext = As(f.Admin.Id) }
            .Create(new NewGroupBuyRequest("Noodle week", null, 7, [new NewGroupBuyProduct(f.Product.Id, 30, 20)],
                SupplierId: f.Supplier.Id, AreaRadiusKm: 30m, ResidenceId: far.Id));
        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task SeveralResidences_GetACopyEach_TitledWithTheirResidence()
    {
        var f = Setup();
        var admin = new AdminGroupBuyController(f.Db, Events) { ControllerContext = As(f.Admin.Id) };

        var result = await admin.Create(new NewGroupBuyRequest("Noodle week", null, 7, [new NewGroupBuyProduct(f.Product.Id, 30, 20)],
            SupplierId: f.Supplier.Id, AreaRadiusKm: 30m, ResidenceIds: [f.Residence.Id, f.OtherResidence.Id, f.Residence.Id]));

        result.Should().BeOfType<OkObjectResult>();
        var deals = await f.Db.GroupBuys.Include(g => g.Products).OrderBy(g => g.Title).ToListAsync();
        deals.Should().HaveCount(2);
        deals.Select(d => d.ResidenceId).Should().BeEquivalentTo(new Guid?[] { f.Residence.Id, f.OtherResidence.Id });
        deals.Select(d => d.Title).Should().Equal("Noodle week · Res A", "Noodle week · Res B");
        deals.Should().OnlyContain(d => d.Status == "awaiting_supplier" && d.Products.Count == 1);

        // Each copy is published on its own
        foreach (var d in deals) (await admin.Publish(d.Id)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SeveralResidences_OneOutsideTheArea_CreatesNone()
    {
        var f = Setup();
        var far = new Residence { Name = "Res Far", Campus = "UCT", Address = "Cape Town", Province = "Western Cape", Latitude = -33.95, Longitude = 18.46 };
        f.Db.Residences.Add(far);
        f.Db.SaveChanges();

        var result = await new AdminGroupBuyController(f.Db, Events) { ControllerContext = As(f.Admin.Id) }
            .Create(new NewGroupBuyRequest("Noodle week", null, 7, [new NewGroupBuyProduct(f.Product.Id, 30, 20)],
                SupplierId: f.Supplier.Id, AreaRadiusKm: 30m, ResidenceIds: [f.Residence.Id, far.Id]));

        result.Should().BeOfType<BadRequestObjectResult>();
        f.Db.GroupBuys.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Noodle week", "Res A", "Noodle week · Res A")]
    [InlineData("A very long deal title that goes on and on about noodles and more noodles!!", "Res A", "A very long deal title that goes on and on about noodles and more noodles · Res A")]
    public void TheResidenceName_IsAddedWithinTheTitleLimit(string title, string residence, string expected)
    {
        var result = AdminGroupBuyController.WithResidence(title, residence);
        result.Length.Should().BeLessThanOrEqualTo(80);
        result.Should().EndWith(" · Res A");
        if (title.Length + 8 <= 80) result.Should().Be(expected);
    }
}
