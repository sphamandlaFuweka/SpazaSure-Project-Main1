using SpazaSure.Shared.Models;

namespace SpazaSure.Infrastructure.Entities;

public class Order : BaseEntity
{
    public string OrderNumber { get; set; } = string.Empty;
    public Guid ShopId { get; set; }
    public Guid SupplierId { get; set; }
    public Guid? GroupBuyId { get; set; }
    public Guid? GroupBuyParticipantId { get; set; }
    public string Status { get; set; } = "draft";
    public string DeliveryType { get; set; } = "standard";
    public string? DeliveryAddress { get; set; }
    public double? DeliveryLatitude { get; set; }
    public double? DeliveryLongitude { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal DeliveryMarkup { get; set; } = 50;
    public decimal? DeliveryDistanceKm { get; set; }
    public decimal PlatformCommission { get; set; }
    public decimal TotalAmount { get; set; }
    public string PaymentMethod { get; set; } = "invoice";
    public string PaymentStatus { get; set; } = "pending";
    public Guid? PaymentCheckoutId { get; set; }
    public string? PaymentProviderReference { get; set; }
    /// <summary>Identifies orders funded through a Paystack split rather than a later supplier transfer.</summary>
    public string? PaystackSplitCode { get; set; }
    public string? RejectionReason { get; set; }
    public string? Notes { get; set; }
    /// <summary>
    /// The order's own 6-digit code (unique, see OrderDeliveryCodes). The shop shows it to the
    /// driver, who types or scans it to confirm the goods reached the right shop.
    /// </summary>
    public string? DeliveryCode { get; set; }
    /// <summary>Wrong codes the driver entered; delivery confirmation locks at OrderDeliveryCodes.MaxAttempts.</summary>
    public int DeliveryCodeAttempts { get; set; }
    /// <summary>When the order reached "delivered"; payouts become available PayoutDelayDays later.</summary>
    public DateTime? DeliveredAt { get; set; }
    /// <summary>When the supplier share was paid or allocated to their Paystack subaccount.</summary>
    public DateTime? PaidOutAt { get; set; }
    public string? PayoutReference { get; set; }
    /// <summary>When an automatic Paystack payout to the supplier was started; PaidOutAt is set once it succeeds.</summary>
    public DateTime? PayoutInitiatedAt { get; set; }
    /// <summary>When the supplier was reminded to accept an order still waiting for them.</summary>
    public DateTime? AcceptReminderSentAt { get; set; }
    /// <summary>When admins were told the supplier still hadn't accepted it.</summary>
    public DateTime? AcceptLateAlertAt { get; set; }
    /// <summary>The branch (warehouse) the order ships from; null for the head office.</summary>
    public Guid? SupplierBranchId { get; set; }
    /// <summary>The driver an admin allocated to deliver this order.</summary>
    public Guid? DriverId { get; set; }
    public DateTime? DriverAssignedAt { get; set; }
    /// <summary>A student's order: the residence it goes to and the residence delivery day it is on.</summary>
    public Guid? ResidenceId { get; set; }
    public DateOnly? ResidenceDeliveryDate { get; set; }
    /// <summary>When the driver confirmed, on their link, that they collected the order from the supplier.</summary>
    public DateTime? CollectedAt { get; set; }
    /// <summary>Where the phone was when delivery was confirmed, as proof the driver was at the shop.</summary>
    public double? DeliveredLatitude { get; set; }
    public double? DeliveredLongitude { get; set; }
    /// <summary>Who confirmed delivery: driver (after confirming the shop number), shop or admin.</summary>
    public string? DeliveredBy { get; set; }
    /// <summary>What SpazaSure paid the driver for this delivery (the shop's delivery fee is SpazaSure's income).</summary>
    public decimal? DriverPay { get; set; }
    public DateTime? DriverPaidAt { get; set; }
    /// <summary>Bank or EFT reference of the driver payment.</summary>
    public string? DriverPayReference { get; set; }

    public SpazaShop Shop { get; set; } = null!;
    public SupplierBranch? SupplierBranch { get; set; }
    public Driver? Driver { get; set; }
    public Supplier Supplier { get; set; } = null!;
    public GroupBuy? GroupBuy { get; set; }
    public GroupBuyParticipant? GroupBuyParticipant { get; set; }
    public ICollection<OrderItem> Items { get; set; } = [];
}

public class OrderItem : BaseEntity
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal OriginalUnitPrice { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    /// <summary>The supplier's line total: what the supplier is paid for this line.</summary>
    public decimal LineTotal { get; set; }
    /// <summary>The unit price the shop pays and sees: the supplier price plus SpazaSure's fee (see ShopPricing).</summary>
    public decimal ShopUnitPrice { get; set; }
    public decimal ShopLineTotal { get; set; }

    public Order Order { get; set; } = null!;
    public Product Product { get; set; } = null!;
}
