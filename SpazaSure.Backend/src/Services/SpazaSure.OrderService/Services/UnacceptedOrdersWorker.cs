using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.OrderService.Services;

/// <summary>
/// Chases orders a supplier hasn't accepted, so a shop that has paid isn't left waiting: the
/// supplier is reminded after <see cref="RemindAfter"/>, and admins are alerted after
/// <see cref="AlertAfter"/> so someone can call the supplier or cancel and refund.
/// </summary>
public static class UnacceptedOrders
{
    public static readonly TimeSpan RemindAfter = TimeSpan.FromHours(12);
    public static readonly TimeSpan AlertAfter = TimeSpan.FromHours(24);
    /// <summary>Older orders are left alone (abandoned, or from before these reminders existed).</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(7);

    /// <summary>Orders waiting for the supplier that the shop has committed to (paid, wallet or cash).</summary>
    private static IQueryable<Infrastructure.Entities.Order> Waiting(SpazaSureDbContext db, DateTime now) =>
        db.Orders.Where(o => (o.Status == "pending" || o.Status == "confirmed") && o.GroupBuyId == null
            && o.CreatedAt >= now - LookBack
            && !(o.PaymentMethod == "paystack" && o.PaymentStatus != "paid"));

    /// <summary>Returns how many reminders and alerts were sent.</summary>
    public static async Task<int> RunOnceAsync(SpazaSureDbContext db, EventPublisher events, DateTime now, CancellationToken ct = default)
    {
        var sent = 0;
        var remindBefore = now - RemindAfter;
        var toRemind = await Waiting(db, now)
            .Where(o => o.AcceptReminderSentAt == null && o.CreatedAt <= remindBefore)
            .Select(o => new { Order = o, SupplierUserId = o.Supplier.UserId })
            .Take(200)
            .ToListAsync(ct);
        foreach (var x in toRemind)
        {
            x.Order.AcceptReminderSentAt = now;
            events.PublishNotification(x.SupplierUserId.ToString(), "order", "Order waiting for you",
                $"Order {x.Order.OrderNumber} (R{x.Order.Subtotal:F2}) has been waiting since "
                + $"{x.Order.CreatedAt.AddHours(2):d MMM HH:mm}. Accept it or let the shop know if you can't supply it.",
                "high", x.Order.Id.ToString(), "order.reminder");
            sent++;
        }
        await db.SaveChangesAsync(ct);

        var alertBefore = now - AlertAfter;
        var late = await Waiting(db, now)
            .Where(o => o.AcceptLateAlertAt == null && o.CreatedAt <= alertBefore)
            .Select(o => new { Order = o, Supplier = o.Supplier.CompanyName, Shop = o.Shop.ShopName })
            .Take(200)
            .ToListAsync(ct);
        foreach (var x in late)
        {
            x.Order.AcceptLateAlertAt = now;
            await AdminAlerts.NotifyAdminsAsync(db, events, "order", "Order not accepted",
                $"{x.Supplier} hasn't accepted order {x.Order.OrderNumber} from {x.Shop} after "
                + $"{(now - x.Order.CreatedAt).TotalHours:0} hours. Call the supplier, or cancel it so the shop is refunded.",
                x.Order.Id.ToString());
            sent++;
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }
}

public sealed class UnacceptedOrdersWorker(IServiceScopeFactory scopeFactory, ILogger<UnacceptedOrdersWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); // let the service finish starting
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var sent = await UnacceptedOrders.RunOnceAsync(
                    scope.ServiceProvider.GetRequiredService<SpazaSureDbContext>(),
                    scope.ServiceProvider.GetRequiredService<EventPublisher>(), DateTime.UtcNow, stoppingToken);
                if (sent > 0) logger.LogInformation("{Count} reminders about unaccepted orders sent", sent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Unaccepted orders check failed");
            }
            await Task.Delay(Interval, stoppingToken);
        }
    }
}
