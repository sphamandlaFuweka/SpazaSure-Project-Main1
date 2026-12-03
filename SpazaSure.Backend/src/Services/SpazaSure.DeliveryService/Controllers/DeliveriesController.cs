using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;

namespace SpazaSure.DeliveryService.Controllers;

/// <summary>Admins allocate drivers to orders that still have to be delivered.</summary>
[ApiController]
[Route("api/admin/deliveries")]
[Authorize(Roles = "admin")]
public class DeliveriesController(SpazaSureDbContext db, EventPublisher events, DriverAlerts? driverAlerts = null) : ControllerBase
{
    /// <summary>
    /// Orders waiting for or on their way to a shop. "unassigned" lists the ones without a driver,
    /// "assigned" the ones with one; anything else lists both.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string filter = "open")
    {
        var query = db.Orders.AsNoTracking()
            .Include(o => o.Shop).Include(o => o.Supplier).Include(o => o.SupplierBranch).Include(o => o.Driver)
            .Where(o => DriversController.OpenStatuses.Contains(o.Status) && o.Status != "pending" && o.DeliveryType != "pickup");
        query = filter switch
        {
            "unassigned" => query.Where(o => o.DriverId == null),
            "assigned" => query.Where(o => o.DriverId != null),
            _ => query,
        };
        var orders = await query.OrderBy(o => o.DriverId != null).ThenBy(o => o.CreatedAt).Take(300).ToListAsync();
        return Ok(ApiResponse<object>.Ok(orders.Select(Project).ToList()));
    }

    /// <summary>Allocates a driver to the order, or takes the driver off it when DriverId is null.</summary>
    [HttpPut("{orderId:guid}/driver")]
    public async Task<IActionResult> Assign(Guid orderId, [FromBody] AssignDriverRequest req)
    {
        var order = await db.Orders.Include(o => o.Shop).Include(o => o.Supplier).Include(o => o.SupplierBranch)
            .FirstOrDefaultAsync(o => o.Id == orderId);
        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));
        if (!DriversController.OpenStatuses.Contains(order.Status))
            return BadRequest(ApiResponse.Fail("Drivers can only be allocated to orders that haven't been delivered or cancelled."));

        Driver? driver = null;
        if (req.DriverId is { } driverId)
        {
            driver = await db.Drivers.Include(d => d.Documents).FirstOrDefaultAsync(d => d.Id == driverId);
            if (driver is null) return NotFound(ApiResponse.Fail("Driver not found."));
            if (!driver.IsActive) return BadRequest(ApiResponse.Fail($"{driver.FullName} is switched off. Switch them on first."));
            // Only drivers with a valid licence, PrDP and ID on file deliver for SpazaSure
            if (DriverPaperwork.Problems(driver) is { Count: > 0 } problems)
                return BadRequest(ApiResponse.Fail(
                    $"{driver.FullName} can't be allocated yet: {string.Join("; ", problems).ToLowerInvariant()}. Upload their documents on the Drivers tab.",
                    problems));
        }

        var changed = order.DriverId != driver?.Id;
        var previousDriverId = order.DriverId;
        order.DriverId = driver?.Id;
        order.Driver = driver;
        order.DriverAssignedAt = driver is null ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();

        if (changed && driverAlerts is not null)
        {
            // The new driver gets a phone alert; one taken off the order hears so too
            if (driver is not null)
                await driverAlerts.SendAsync(driver, "New delivery for you",
                    $"Order {order.OrderNumber}: collect from {Tracking.PickupName(order)}, deliver to {order.Shop.ShopName}. Open SpazaSure for directions.",
                    order.OrderNumber);
            if (previousDriverId is { } oldId && await db.Drivers.FirstOrDefaultAsync(d => d.Id == oldId && d.IsActive) is { } oldDriver)
                await driverAlerts.SendAsync(oldDriver, "Delivery taken off you",
                    $"Order {order.OrderNumber} has been given to another driver. You don't need to deliver it.", order.OrderNumber);
        }

        if (changed && driver is not null)
            events.PublishNotification(
                supplierId: order.Shop.UserId.ToString(),
                type: "delivery",
                title: "Driver allocated",
                message: $"{driver.FullName} ({driver.VehicleType}, {driver.VehicleRegistration}) will deliver order {order.OrderNumber}. " +
                         $"Their badge code is {driver.BadgeCode}. Follow them on the map once the order is on its way.",
                priority: "normal",
                referenceId: order.Id.ToString(),
                routingKey: "order.driver_assigned");

        return Ok(ApiResponse<object>.Ok(Project(order),
            driver is null ? "Driver removed from the order." : $"{driver.FullName} is delivering this order."));
    }

    // ── Residence runs: every student's order for one residence and delivery day, delivered together ──

    private IQueryable<Order> OpenResidenceOrders() => db.Orders
        .Include(o => o.Shop).Include(o => o.Supplier).Include(o => o.SupplierBranch).Include(o => o.Driver)
        .Where(o => o.ResidenceId != null && DriversController.OpenStatuses.Contains(o.Status) && o.Status != "pending");

    /// <summary>Open student orders grouped by residence and delivery day, soonest first.</summary>
    [HttpGet("residences")]
    public async Task<IActionResult> Residences()
    {
        var orders = await OpenResidenceOrders().AsNoTracking().Take(2000).ToListAsync();
        var residenceIds = orders.Select(o => o.ResidenceId!.Value).Distinct().ToList();
        var residences = await db.Residences.AsNoTracking().Where(r => residenceIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id);

        var runs = orders
            .GroupBy(o => (Residence: o.ResidenceId!.Value, Date: o.ResidenceDeliveryDate))
            .OrderBy(g => g.Key.Date).ThenBy(g => residences.GetValueOrDefault(g.Key.Residence)?.Name)
            .Select(g =>
            {
                var r = residences.GetValueOrDefault(g.Key.Residence);
                var drivers = g.Where(o => o.Driver is not null).Select(o => o.Driver!.FullName).Distinct().ToList();
                return new
                {
                    ResidenceId = g.Key.Residence,
                    Residence = r?.Name ?? "Residence removed",
                    r?.Campus, r?.Address, r?.Latitude, r?.Longitude,
                    g.Key.Date,
                    Orders = g.Count(),
                    Students = g.Select(o => o.ShopId).Distinct().Count(),
                    Suppliers = g.Select(o => o.Supplier.CompanyName).Distinct().ToList(),
                    Unassigned = g.Count(o => o.DriverId == null),
                    Drivers = drivers,
                    Items = g.OrderBy(o => o.Shop.ShopName).Select(Project).ToList(),
                };
            }).ToList();
        return Ok(ApiResponse<object>.Ok(runs));
    }

    /// <summary>Gives every open order in the run to one driver (or takes the driver off them all).</summary>
    [HttpPut("residences/{residenceId:guid}/{date}/driver")]
    public async Task<IActionResult> AssignRun(Guid residenceId, DateOnly date, [FromBody] AssignDriverRequest req)
    {
        var ids = await OpenResidenceOrders().AsNoTracking()
            .Where(o => o.ResidenceId == residenceId && o.ResidenceDeliveryDate == date).Select(o => o.Id).ToListAsync();
        if (ids.Count == 0) return NotFound(ApiResponse.Fail("No open orders for this residence and day."));

        foreach (var id in ids)
        {
            // The same checks and alerts as allocating one order; the first refusal stops the run
            var result = await Assign(id, req);
            if (result is not OkObjectResult) return result;
        }
        return Ok(ApiResponse.Ok(req.DriverId is null
            ? $"Driver removed from {ids.Count} orders."
            : $"{ids.Count} orders allocated to the driver."));
    }

    /// <summary>Tells every student in the run their delivery is on its way (push, or SMS without the app).</summary>
    [HttpPost("residences/{residenceId:guid}/{date}/notify")]
    public async Task<IActionResult> NotifyRun(Guid residenceId, DateOnly date, [FromBody] NotifyRunRequest? req)
    {
        var residence = await db.Residences.AsNoTracking().FirstOrDefaultAsync(r => r.Id == residenceId);
        if (residence is null) return NotFound(ApiResponse.Fail("Residence not found."));
        var orders = await OpenResidenceOrders().AsNoTracking()
            .Where(o => o.ResidenceId == residenceId && o.ResidenceDeliveryDate == date).ToListAsync();
        if (orders.Count == 0) return NotFound(ApiResponse.Fail("No open orders for this residence and day."));

        var message = string.IsNullOrWhiteSpace(req?.Message)
            ? $"Your SpazaSure order is on its way to {residence.Name}. Have your delivery code ready."
            : req!.Message!.Trim();
        if (message.Length > 300) return BadRequest(ApiResponse.Fail("Keep the message under 300 characters."));

        foreach (var student in orders.GroupBy(o => o.Shop.UserId))
            events.PublishNotification(
                supplierId: student.Key.ToString(),
                type: "delivery",
                title: "Delivery on its way",
                message: message,
                priority: "high",
                referenceId: student.First().Id.ToString(),
                routingKey: "order.dispatched");
        return Ok(ApiResponse.Ok($"Told {orders.Select(o => o.Shop.UserId).Distinct().Count()} students."));
    }

    private static object Project(Order o) => new
    {
        o.Id, o.OrderNumber, o.Status, o.PaymentStatus, o.DeliveryType, o.CreatedAt,
        ShopName = o.Shop.ShopName, BuyerType = o.Shop.AccountType, ShopPhone = o.Shop.Phone, o.DeliveryAddress, o.DeliveryLatitude, o.DeliveryLongitude,
        SupplierName = o.Supplier.CompanyName,
        Pickup = Tracking.Pickup(o),
        o.DeliveryDistanceKm,
        Driver = o.Driver is null ? null : new { o.Driver.Id, o.Driver.FullName, o.Driver.Phone, o.Driver.VehicleRegistration, o.Driver.LastSeenAt },
        o.DriverAssignedAt,
        o.ResidenceId, o.ResidenceDeliveryDate,
    };
}

public record AssignDriverRequest(Guid? DriverId);
public record NotifyRunRequest(string? Message);

/// <summary>Where an order is: for the shop that ordered it, its supplier and admins.</summary>
[ApiController]
[Route("api/delivery/orders/{orderId:guid}/tracking")]
[Authorize]
public class TrackingController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid orderId)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Shop).Include(o => o.Supplier).Include(o => o.SupplierBranch).Include(o => o.Driver)
            .FirstOrDefaultAsync(o => o.Id == orderId);
        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));
        var allowed = User.IsInRole("admin") || order.Shop.UserId == userId || order.Supplier.UserId == userId;
        if (!allowed) return NotFound(ApiResponse.Fail("Order not found."));
        return Ok(ApiResponse<object>.Ok(Tracking.Project(order)));
    }
}

internal static class Tracking
{
    /// <summary>A driver position older than this isn't shown; the driver probably stopped sharing.</summary>
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(30);

    public static string PickupName(Order o) =>
        o.SupplierBranch is { } b ? $"{o.Supplier.CompanyName} - {b.Name}" : o.Supplier.CompanyName;

    public static object Pickup(Order o) => o.SupplierBranch is { } b
        ? new { Name = $"{o.Supplier.CompanyName} - {b.Name}", b.Address, Latitude = (double?)b.Latitude, Longitude = (double?)b.Longitude }
        : new { Name = o.Supplier.CompanyName, Address = o.Supplier.Address ?? "", o.Supplier.Latitude, o.Supplier.Longitude };

    public static object Project(Order o)
    {
        var d = o.Driver;
        // Only while the goods are on the road, and only a recent position
        var live = d is not null && o.Status == "dispatched" &&
                   d.LastLatitude is not null && d.LastSeenAt is { } seen && DateTime.UtcNow - seen < FreshFor;
        return new
        {
            OrderId = o.Id, o.OrderNumber, o.Status,
            Pickup = Pickup(o),
            Destination = new { o.DeliveryAddress, Latitude = o.DeliveryLatitude ?? o.Shop.Latitude, Longitude = o.DeliveryLongitude ?? o.Shop.Longitude },
            Driver = d is null ? null : new { d.FullName, d.Phone, d.VehicleType, d.VehicleRegistration, d.BadgeCode },
            DriverLocation = live ? new { Latitude = d!.LastLatitude, Longitude = d.LastLongitude, UpdatedAt = d.LastSeenAt } : null,
        };
    }
}
