using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Marks a Paystack checkout's orders as paid once Paystack has confirmed the payment. Used by the
/// Paystack webhook, and as a fallback when the shop comes back from paying or a supplier accepts an
/// order, so a missed or late webhook never leaves a paid order looking unpaid.
/// </summary>
public static class OrderPayments
{
    /// <summary>
    /// Whether Paystack confirmed either the legacy base total or the exact fee-inclusive total.
    /// </summary>
    public static bool CoversOrders(long paidMinorUnits, IEnumerable<Order> orders) =>
        PaystackFeeCalculator.MatchesPaidAmount(paidMinorUnits, orders.Sum(o => o.TotalAmount));

    /// <summary>All orders paid for in one Paystack checkout, with what notifications need.</summary>
    public static Task<List<Order>> ForReferenceAsync(SpazaSureDbContext db, string reference, CancellationToken ct) =>
        db.Orders.Include(o => o.Supplier).Include(o => o.Shop)
            .Where(o => o.PaymentProviderReference == reference)
            .ToListAsync(ct);

    /// <summary>
    /// Marks the unpaid orders paid, takes their stock, saves, and tells each supplier and the shop.
    /// Returns the orders that were newly marked paid (none if they already were).
    /// </summary>
    public static async Task<List<Order>> MarkPaidAsync(
        SpazaSureDbContext db, EventPublisher events, IReadOnlyCollection<Order> orders, CancellationToken ct)
    {
        // Paid, refunded or being refunded orders are never handled again
        var unpaid = orders.Where(o => o.PaymentStatus is not ("paid" or "refunded" or "refund_needed" or "refund_pending")).ToList();
        if (unpaid.Count == 0) return unpaid;

        // Paid after the order was already cancelled (the checkout was still open): the shop gets
        // the money back instead of a cancelled order marked paid
        var cancelled = unpaid.Where(o => o.Status == "cancelled").ToList();
        foreach (var order in cancelled)
            await ReturnLatePaymentAsync(db, events, order, ct);
        unpaid = unpaid.Except(cancelled).ToList();
        if (unpaid.Count == 0)
        {
            await db.SaveChangesAsync(ct);
            return unpaid;
        }

        // Card orders take their stock once paid, under a lock so two payments can't take the same units
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        var shortOrders = new List<(Order Order, List<OrderStock.Shortfall> Missing)>();
        foreach (var order in unpaid)
        {
            var heldStock = OrderStock.Holds(order);
            order.PaymentMethod = "paystack";
            order.PaymentStatus = "paid";
            if (!string.IsNullOrWhiteSpace(order.PaystackSplitCode))
            {
                order.PaidOutAt = DateTime.UtcNow;
                order.PayoutReference = order.PaymentProviderReference;
            }
            var missing = await OrderStock.SyncAsync(db, order, heldStock, ct);
            if (missing.Count > 0) shortOrders.Add((order, missing));
        }
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        // Paid, but the stock sold out before the payment came through: someone must sort it out
        foreach (var (order, missing) in shortOrders)
            await AdminAlerts.NotifyAdminsAsync(db, events, "order", "Paid order is short of stock",
                $"Order {order.OrderNumber} was paid but there wasn't enough stock: "
                + string.Join(", ", missing.Select(m => $"{m.ProductName} ({m.Missing} short)"))
                + ". Check with the supplier; cancel it if it can't be filled (the shop is refunded).",
                order.Id.ToString());

        foreach (var order in unpaid)
        {
            events.PublishNotification(
                supplierId: order.Supplier.UserId.ToString(),
                type: "order",
                title: "New Order Received",
                message: $"{order.Shop.ShopName}{(order.Shop.AccountType == ShopAccountTypes.BulkBuyer ? " (Bulk Buyer)" : "")} placed order {order.OrderNumber}. Product share: R{order.Subtotal:F2}."
                    + (string.IsNullOrWhiteSpace(order.PaystackSplitCode)
                        ? ""
                        : " Your share was allocated to your Paystack subaccount."),
                priority: order.Subtotal > 1000 ? "high" : "normal",
                referenceId: order.Id.ToString(),
                routingKey: "order.placed");
        }
        // Tell the shop its payment went through (one message per checkout)
        events.PublishNotification(
            supplierId: unpaid[0].Shop.UserId.ToString(),
            type: "order",
            title: "Payment received",
            message: $"Your order total is R{unpaid.Sum(o => o.TotalAmount):F2} for {string.Join(", ", unpaid.Select(o => o.OrderNumber))}, and your Paystack payment is confirmed. Your supplier has been notified.",
            referenceId: unpaid[0].Id.ToString(),
            routingKey: "order.paid");
        return unpaid;
    }

    /// <summary>
    /// A cancelled order that was paid anyway: shops get the money in their SpazaSure wallet straight
    /// away; Bulk Buyers (no wallet) are refunded by an admin, who is alerted. Does not save.
    /// </summary>
    private static async Task ReturnLatePaymentAsync(SpazaSureDbContext db, EventPublisher events, Order order, CancellationToken ct)
    {
        order.PaymentMethod = "paystack";
        var shopUserId = order.Shop.UserId.ToString();
        if (order.Shop.AccountType == ShopAccountTypes.BulkBuyer)
        {
            order.PaymentStatus = "refund_needed"; // CancelledCardOrders.RefundNeeded
            await AdminAlerts.NotifyAdminsAsync(db, events, "finance", "Refund needed",
                $"Order {order.OrderNumber} was paid (R{order.TotalAmount:F2}) after it had been cancelled. Refund the Bulk Buyer in Paystack.",
                order.Id.ToString());
            events.PublishNotification(shopUserId, "order", "Payment for a cancelled order",
                $"Your payment for order {order.OrderNumber} came through after the order was cancelled. SpazaSure will refund R{order.TotalAmount:F2} to your card.",
                referenceId: order.Id.ToString());
            return;
        }

        var reference = $"{order.PaymentProviderReference}:{order.OrderNumber}";
        if (!await db.ShopWalletTransactions.AnyAsync(t => t.Reference == reference, ct))
        {
            var credit = new ShopWalletTransaction
            {
                ShopId = order.ShopId,
                Amount = order.TotalAmount,
                Type = "top_up",
                Status = "approved",
                Method = "paystack",
                Reference = reference,
                Notes = $"Card payment for order {order.OrderNumber}, which was cancelled before the payment came through.",
                ApprovedAt = DateTime.UtcNow,
            };
            db.ShopWalletTransactions.Add(credit);
            await ShopWallet.SyncTopUpAsync(db, credit, ct);
        }
        order.PaymentStatus = "refunded";
        events.PublishNotification(shopUserId, "wallet", "Payment added to your wallet",
            $"Your card payment of R{order.TotalAmount:F2} for order {order.OrderNumber} came through after the order was cancelled, so it was added to your SpazaSure wallet.",
            referenceId: order.Id.ToString());
    }
}
