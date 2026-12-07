using Microsoft.Extensions.Logging;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;

namespace SpazaSure.OrderService.Services;

/// <summary>
/// Gives the shop its money back when an order it paid for by card is cancelled (by the supplier
/// or by SpazaSure). Wallet orders are refunded by the ledger; this covers Paystack.
/// </summary>
public static class CancelledCardOrders
{
    /// <summary>PaymentStatus while Paystack is still processing the refund.</summary>
    public const string RefundPending = "refund_pending";
    /// <summary>PaymentStatus when an admin must refund the shop by hand.</summary>
    public const string RefundNeeded = "refund_needed";

    /// <summary>A cancelled card order that was paid and hasn't been refunded yet.</summary>
    public static bool NeedsRefund(Order order) =>
        order.Status == "cancelled" && order.PaymentMethod == "paystack" && order.PaymentStatus == "paid";

    /// <summary>
    /// Starts the refund and returns what to tell the shop. When it can't be done automatically
    /// (Paystack unavailable, or the supplier was already paid through a split), the order is
    /// marked for a manual refund and admins are alerted. Saves the order.
    /// </summary>
    public static async Task<string> RefundAsync(
        SpazaSureDbContext db, OrderPaystackPaymentService? paystack, EventPublisher events, Order order,
        ILogger? logger = null, CancellationToken ct = default)
    {
        if (!NeedsRefund(order)) return "";
        var amount = $"R{order.TotalAmount:F2}";

        // With a split the supplier's share already left SpazaSure, so an admin decides
        var automatic = paystack is { IsConfigured: true }
            && !string.IsNullOrWhiteSpace(order.PaymentProviderReference)
            && string.IsNullOrWhiteSpace(order.PaystackSplitCode);
        if (automatic)
        {
            try
            {
                var refund = await paystack!.RefundAsync(order.PaymentProviderReference!, order.TotalAmount,
                    $"Refund for cancelled order {order.OrderNumber}", ct);
                if (refund.Status is not ("failed" or "reversed"))
                {
                    order.PaymentStatus = string.Equals(refund.Status, "processed", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(refund.Status, "success", StringComparison.OrdinalIgnoreCase)
                        ? "refunded" : RefundPending;
                    order.Notes = Append(order.Notes, $"Paystack refund {refund.Id} ({refund.Status}).");
                    await db.SaveChangesAsync(ct);
                    return $" {amount} is being refunded to the card you paid with. Banks usually take 3 to 10 working days.";
                }
                order.Notes = Append(order.Notes, $"Paystack refund {refund.Id} {refund.Status}.");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                logger?.LogWarning(ex, "Automatic refund failed for order {OrderNumber}", order.OrderNumber);
            }
        }

        order.PaymentStatus = RefundNeeded;
        await db.SaveChangesAsync(ct);
        await AdminAlerts.NotifyAdminsAsync(db, events, "finance", "Refund needed",
            $"Order {order.OrderNumber} was cancelled after the shop paid {amount} by card. Refund the shop in Paystack"
            + (string.IsNullOrWhiteSpace(order.PaystackSplitCode) ? "." : " and recover the supplier's split share."),
            order.Id.ToString());
        return $" SpazaSure will refund {amount} to the card you paid with.";
    }

    private static string Append(string? notes, string line) =>
        string.IsNullOrWhiteSpace(notes) ? line : $"{notes}\n{line}";
}
