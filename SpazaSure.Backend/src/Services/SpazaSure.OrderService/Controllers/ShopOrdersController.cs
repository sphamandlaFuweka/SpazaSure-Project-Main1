using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;
using SpazaSure.OrderService.Services;
using System.Security.Claims;

namespace SpazaSure.OrderService.Controllers;

/// <summary>
/// Checkout and orders for buyers: spaza shops, and Bulk Buyer shoppers (on
/// api/customer/bulk/orders), who order through their buyer account with the same flow (see BulkBuying).
/// </summary>
[ApiController]
[Route("api/shop/orders")]
[Route("api/customer/bulk/orders")]
[Authorize(Roles = "spaza_owner,customer")]
public class ShopOrdersController(
    SpazaSureDbContext db,
    OrderPaystackPaymentService paystackPayments,
    EventPublisher events,
    PaystackSplitPaymentService splitPayments) : ControllerBase
{
    public const string CashOnDelivery = "cash_on_delivery";
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private bool IsShopper => User.IsInRole("customer");

    /// <summary>
    /// The caller's buyer account: their shop, or a shopper's Bulk Buyer account. Shoppers need an
    /// active Bulk Buyer plan to start new orders, but can always see, pay and confirm earlier ones.
    /// </summary>
    private async Task<(SpazaShop? Buyer, IActionResult? Refusal)> BuyerAsync(bool forNewOrder = false, bool tracked = true)
    {
        if (IsShopper)
        {
            if (forNewOrder && !await BulkBuying.IsActiveAsync(db, UserId))
                return (null, StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail(BulkBuying.RequiredMessage)));
            var account = await BulkBuying.BuyerAccountAsync(db, UserId, tracked);
            return account is null ? (null, Conflict(ApiResponse.Fail(BulkBuying.AddressRequiredMessage))) : (account, null);
        }
        var shops = tracked ? db.SpazaShops : db.SpazaShops.AsNoTracking();
        var shop = await shops.FirstOrDefaultAsync(s => s.UserId == UserId && s.AccountType == ShopAccountTypes.Shop);
        return shop is null ? (null, NotFound(ApiResponse.Fail("Shop not found."))) : (shop, null);
    }

    /// <summary>Approved, listed products from active suppliers, with what checkout needs to pick a branch.</summary>
    private Task<List<Product>> LoadOrderableAsync(List<Guid> productIds) =>
        db.Products
            .Include(p => p.Supplier).ThenInclude(s => s.Branches)
            .Include(p => p.BranchStock)
            .Where(p => productIds.Contains(p.Id) && p.IsAvailable && p.IsApproved
                && (p.Supplier.Status == "active" || p.Supplier.Status == "verified"))
            .ToListAsync();

    /// <summary>Where each supplier's part of the cart ships from, keyed by supplier id.</summary>
    private static Dictionary<Guid, BranchStock.Choice> Plan(
        SpazaShop shop, List<Product> products, List<PlaceOrderItemRequest> lines, PlatformRules rules) =>
        lines.GroupBy(i => products.First(p => p.Id == i.ProductId).SupplierId)
            .ToDictionary(g => g.Key, g => BranchStock.ChooseLocation(
                shop,
                products.First(p => p.SupplierId == g.Key).Supplier,
                rules.SupplierReachKm,
                g.Select(i => (products.First(p => p.Id == i.ProductId), i.Quantity)).ToList()));

    /// <summary>
    /// What checkout will charge before the shop pays: per supplier, the branch it ships from, the
    /// distance and the delivery fee, or the stock problem that stops it.
    /// </summary>
    [HttpPost("quote")]
    public async Task<IActionResult> Quote([FromBody] QuoteOrderRequest req)
    {
        var (shop, refusal) = await BuyerAsync(forNewOrder: true, tracked: false);
        if (shop is null) return refusal!;
        if (req.Items is null || req.Items.Count == 0) return BadRequest(ApiResponse.Fail("Add at least one item."));

        var lines = req.Items.GroupBy(i => i.ProductId)
            .Select(g => new PlaceOrderItemRequest(g.Key, g.Sum(i => i.Quantity), 0m)).ToList();
        var products = await LoadOrderableAsync(lines.Select(l => l.ProductId).ToList());
        var missing = lines.Where(l => products.All(p => p.Id != l.ProductId)).Select(l => l.ProductId).ToList();
        lines = lines.Where(l => !missing.Contains(l.ProductId)).ToList();
        var rules = await PlatformSettingsStore.LoadAsync(db);
        var markup = BulkBuying.Markup(shop, rules);
        var minimum = BulkBuying.MinOrderAmount(shop, rules);
        var residence = shop.ResidenceId is { } residenceId
            ? await db.Residences.AsNoTracking().FirstOrDefaultAsync(r => r.Id == residenceId) : null;
        var residenceDate = residence is null ? null : StudentResidences.NextDeliveryDate(residence, DateTime.UtcNow);
        var residenceScheduleProblem = residence is not null && residenceDate is null;

        var suppliers = Plan(shop, products, lines, rules).Select(entry =>
        {
            var (supplierId, choice) = (entry.Key, entry.Value);
            var supplier = products.First(p => p.SupplierId == supplierId).Supplier;
            // What the shop pays for the goods: prices with SpazaSure's fee built in
            var subtotal = lines.Where(l => products.First(p => p.Id == l.ProductId).SupplierId == supplierId)
                .Sum(l => ShopPricing.Line(products.First(p => p.Id == l.ProductId).Price, l.Quantity, markup).ShopLineTotal);
            return new
            {
                SupplierId = supplierId,
                SupplierName = supplier.CompanyName,
                ShipsFrom = choice.From is null ? null : new
                {
                    choice.From.BranchId,
                    Name = choice.From.BranchId is null ? "Head office" : choice.From.Name,
                    choice.From.City,
                },
                DistanceKm = choice.DistanceKm is { } km ? Math.Round(km, 1) : (double?)null,
                Subtotal = subtotal,
                DeliveryFee = choice.From is null ? (decimal?)null : DeliveryFees.For(rules, req.DeliveryType, choice.DistanceKm),
                Problem = choice.Problem ?? MinimumOrder.Problem(minimum, supplier.CompanyName, subtotal),
            };
        }).ToList();

        return Ok(ApiResponse<object>.Ok(new
        {
            // A student's order: which residence delivery run it joins
            ResidenceDelivery = residence is null ? null : new
            {
                Residence = residence.Name,
                Date = residenceDate,
                OrderBy = residenceDate is { } date ? StudentResidences.CutoffText(residence, date) : null,
                Problem = residenceScheduleProblem
                    ? "This residence has no scheduled delivery day yet. Request one from the student page."
                    : null,
            },
            Suppliers = suppliers,
            UnavailableProductIds = missing,
            DeliveryFeeTotal = suppliers.Sum(s => s.DeliveryFee ?? 0m),
            CanCheckout = missing.Count == 0 && suppliers.All(s => s.Problem is null)
                && !residenceScheduleProblem,
        }));
    }

    /// <summary>
    /// Place a new order from the spaza shop mobile app
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> PlaceOrder([FromBody] PlaceOrderRequest req)
    {
        var (shop, refusal) = await BuyerAsync(forNewOrder: true);
        if (shop is null) return refusal!;

        if (req.Items is null || req.Items.Count == 0)
            return BadRequest(ApiResponse.Fail("Order must have at least one item."));
        // The same product added twice (e.g. from two screens) counts as one line.
        var lines = req.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new PlaceOrderItemRequest(g.Key, g.Sum(i => i.Quantity), 0m))
            .ToList();

        // Payment method: Paystack (pay now), the shop's SpazaSure wallet (pay now from its
        // prepaid balance) or cash on delivery (the shop pays SpazaSure on arrival)
        var paymentMethod = req.PaymentMethod?.Trim().ToLowerInvariant() switch
        {
            null or "" or "paystack" => "paystack",
            ShopWallet.PaymentMethod => ShopWallet.PaymentMethod,
            CashOnDelivery or "cod" or "cash" => CashOnDelivery,
            _ => null
        };
        if (paymentMethod is null)
            return BadRequest(ApiResponse.Fail("Choose Paystack, your SpazaSure wallet or cash on delivery."));
        // Bulk Buyer shoppers pay upfront by card: there's no wallet, and no cash on large home orders
        var isBulkBuyer = BulkBuying.IsBulkBuyer(shop);
        if (isBulkBuyer && paymentMethod != "paystack")
            return BadRequest(ApiResponse.Fail("Bulk orders are paid by card with Paystack."));

        // Load products and validate
        var productIds = lines.Select(i => i.ProductId).ToList();
        // Same rule as the marketplace: only approved, listed products from active suppliers.
        var products = await LoadOrderableAsync(productIds);

        if (products.Count != lines.Count)
            return BadRequest(ApiResponse.Fail("One or more products are no longer available. Refresh your cart and try again."));

        // Group items by supplier (one order per supplier)
        var grouped = lines.GroupBy(i => products.First(p => p.Id == i.ProductId).SupplierId);
        var rules = await PlatformSettingsStore.LoadAsync(db);
        var markup = BulkBuying.Markup(shop, rules);
        var minimum = BulkBuying.MinOrderAmount(shop, rules);
        // Each supplier's order ships from its nearest branch that has everything in stock. Shops
        // only buy from suppliers near them (also enforced here, not just hidden in the marketplace).
        var shipping = Plan(shop, products, lines, rules);
        var problems = shipping.Values.Where(c => c.Problem is not null).Select(c => c.Problem!).ToList();
        if (problems.Count > 0)
            return BadRequest(ApiResponse.Fail(
                $"{string.Join(" ", problems)} Remove or reduce those items and try again.", problems));
        var isCashOnDelivery = paymentMethod == CashOnDelivery;
        var isWallet = paymentMethod == ShopWallet.PaymentMethod;
        if (isCashOnDelivery && !rules.CashOnDeliveryEnabled)
            return BadRequest(ApiResponse.Fail("Cash on delivery is not available right now. Please pay with Paystack."));
        // Students' orders join their residence's next delivery run
        var residence = shop.ResidenceId is { } residenceId
            ? await db.Residences.AsNoTracking().FirstOrDefaultAsync(r => r.Id == residenceId) : null;
        var residenceDate = residence is null ? null : StudentResidences.NextDeliveryDate(residence, DateTime.UtcNow);
        if (residence is not null && residenceDate is null)
            return BadRequest(ApiResponse.Fail(
                "This residence has no scheduled delivery day yet. Request one from the student page."));
        var createdOrders = new List<Order>();
        var newCodes = new HashSet<string>();
        var checkoutId = Guid.NewGuid();
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Hold the shop's wallet until this checkout commits, so the balance can't be spent twice
        if (isWallet) await ShopWallet.LockAsync(db, shop.Id);
        // Wallet and cash orders take stock now: hold the products and check against the latest stock
        if (isWallet || isCashOnDelivery) await OrderStock.LockAsync(db, products);

        foreach (var group in grouped)
        {
            var supplier = products.First(p => p.SupplierId == group.Key).Supplier;
            var from = shipping[group.Key];
            var orderItems = new List<OrderItem>();
            decimal subtotal = 0;

            foreach (var item in group)
            {
                var product = products.First(p => p.Id == item.ProductId);
                if (item.Quantity < 1)
                    return BadRequest(ApiResponse.Fail($"Choose at least one unit of '{product.Name}'."));
                var available = BranchStock.AvailableAt(product, from.From!.BranchId);
                if (item.Quantity > available)
                    return BadRequest(ApiResponse.Fail($"Only {available} units of '{product.Name}' are available."));

                var unitPrice = product.Price;
                var lineTotal = unitPrice * item.Quantity;
                subtotal += lineTotal;
                var (shopUnitPrice, shopLineTotal) = ShopPricing.Line(unitPrice, item.Quantity, markup);

                orderItems.Add(new OrderItem
                {
                    ProductId = product.Id,
                    Quantity = item.Quantity,
                    OriginalUnitPrice = unitPrice,
                    UnitPrice = unitPrice,
                    DiscountPct = 0m,
                    LineTotal = lineTotal,
                    ShopUnitPrice = shopUnitPrice,
                    ShopLineTotal = shopLineTotal,
                    Product = product
                });
            }

            // Each supplier's order must reach the minimum, in products at the prices the shop pays
            if (MinimumOrder.Problem(minimum, supplier.CompanyName, orderItems.Sum(i => i.ShopLineTotal)) is { } tooSmall)
                return BadRequest(ApiResponse.Fail(tooSmall));

            // Where the money goes: the supplier is paid the subtotal (their own prices). SpazaSure
            // keeps its platform fee, which shops pay as part of the item prices (never as a
            // separate fee), and the delivery fee, from which it pays the driver.
            // Delivery is priced on the distance from the shipping branch (see DeliveryFees)
            var deliveryFee = DeliveryFees.For(rules, req.DeliveryType, from.DistanceKm);
            var deliversToShop = string.IsNullOrWhiteSpace(req.DeliveryAddress) || req.DeliveryAddress == shop.Address;
            var platformCommission = orderItems.Sum(i => i.ShopLineTotal) - subtotal;
            var totalAmount = subtotal + deliveryFee + platformCommission;

            // Random, so two shops checking out at the same moment can't get the same number
            var orderNumber = await OrderNumbers.NewAsync(db);

            var order = new Order
            {
                OrderNumber = orderNumber,
                ShopId = shop.Id,
                SupplierId = group.Key,
                Status = "pending",
                DeliveryType = req.DeliveryType ?? "standard",
                DeliveryAddress = req.DeliveryAddress ?? shop.Address,
                DeliveryLatitude = deliversToShop ? shop.Latitude : null,
                DeliveryLongitude = deliversToShop ? shop.Longitude : null,
                DeliveryDistanceKm = from.DistanceKm is { } km ? Math.Round((decimal)km, 2) : null,
                SupplierBranchId = from.From!.BranchId,
                ResidenceId = residence?.Id,
                ResidenceDeliveryDate = residenceDate,
                // The code the shop shows the driver on arrival; unique across all orders
                DeliveryCode = req.DeliveryType == "pickup" ? null : await OrderDeliveryCodes.NewAsync(db, newCodes),
                Subtotal = subtotal,
                DeliveryFee = deliveryFee,
                PlatformCommission = platformCommission,
                TotalAmount = totalAmount,
                PaymentMethod = paymentMethod,
                // Wallet orders are paid immediately; cash orders are marked paid when
                // delivered (SpazaSure collects the cash); Paystack orders by the webhook
                PaymentStatus = isWallet ? "paid" : "pending",
                PaymentCheckoutId = isCashOnDelivery || isWallet ? null : checkoutId,
                Supplier = supplier,
                Items = orderItems
            };

            db.Orders.Add(order);
            // Wallet and cash orders take stock now; card orders once Paystack confirms payment.
            await OrderStock.SyncAsync(db, order, heldBefore: false);
            if (isWallet) await ShopWallet.SyncOrderAsync(db, order);
            await db.SaveChangesAsync();
            createdOrders.Add(order);
        }

        if (isCashOnDelivery || isWallet)
        {
            var checkoutTotal = createdOrders.Sum(o => o.TotalAmount);
            if (isCashOnDelivery && rules.CashOnDeliveryMaxOrderTotal > 0 && checkoutTotal > rules.CashOnDeliveryMaxOrderTotal)
                return BadRequest(ApiResponse.Fail(
                    $"Cash on delivery is available for orders up to R{rules.CashOnDeliveryMaxOrderTotal:N2}. Your total is R{checkoutTotal:N2}, so please pay with Paystack or split the order."));
            if (isWallet)
            {
                // The new orders are already saved in this transaction, so they're included in the balance
                var balanceAfter = await ShopWallet.BalanceAsync(db, shop.Id);
                if (balanceAfter < 0)
                {
                    var available = balanceAfter + checkoutTotal;
                    return BadRequest(ApiResponse.Fail(
                        $"Your wallet balance is R{Math.Max(available, 0):N2} but this order is R{checkoutTotal:N2}. Top up your wallet or choose another payment method."));
                }
                // The shop's own daily limit on what leaves the wallet (the new orders are already counted)
                var walletSettings = await WalletGuard.LoadAsync(db, shop.Id);
                if (walletSettings?.DailyLimit is not null
                    && WalletGuard.LimitProblem(walletSettings, await WalletGuard.SpentTodayAsync(db, shop.Id, DateTime.UtcNow), checkoutTotal) is { } overLimit)
                    return BadRequest(ApiResponse.Fail(overLimit));
            }

            await transaction.CommitAsync();

            // No online payment step, so suppliers hear about the order straight away.
            // SpazaSure holds the payment (wallet) or collects the cash on delivery, and pays the supplier as usual.
            foreach (var order in createdOrders)
            {
                events.PublishNotification(
                    supplierId: order.Supplier.UserId.ToString(),
                    type: "order",
                    title: "New Order Received",
                    message: isWallet
                        ? $"{shop.ShopName} placed order {order.OrderNumber}. Product value: R{order.Subtotal:F2}."
                        : $"{shop.ShopName} placed order {order.OrderNumber}. Product value: R{order.Subtotal:F2}. SpazaSure collects the shop's payment and pays you for the products as usual.",
                    priority: order.Subtotal > 1000 ? "high" : "normal",
                    referenceId: order.Id.ToString(),
                    routingKey: "order.placed");
            }

            return Ok(ApiResponse<object>.Ok(new
            {
                orders = createdOrders.Select(order => new
                {
                    order.Id,
                    order.OrderNumber,
                    order.Status,
                    order.TotalAmount,
                    supplierName = order.Supplier.CompanyName
                }),
                orderNumber = createdOrders[0].OrderNumber,
                paymentMethod,
                checkoutUrl = (string?)null,
                totalAmount = checkoutTotal
            }));
        }

        var paymentReference = $"SPZ-{Guid.NewGuid():N}";
        OrderPaystackCheckout checkout;
        try
        {
            var splitCode = await splitPayments.CreateSplitAsync(createdOrders, paymentReference, HttpContext.RequestAborted);
            checkout = await paystackPayments.CreateCheckoutAsync(
                createdOrders,
                // Shops often have no email; Paystack still needs one (see PaymentEmail).
                SpazaSure.Shared.Helpers.PaymentEmail.For(shop.Email, shop.Phone, shop.UserId),
                paymentReference,
                splitCode,
                HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            // Nothing is kept: the orders are rolled back with the transaction.
            Console.Error.WriteLine($"[ShopOrders] Paystack checkout failed for shop {shop.Id}: {ex.Message}");
            return StatusCode(StatusCodes.Status502BadGateway, ApiResponse.Fail(isBulkBuyer
                ? "We couldn't open the payment page right now. Please try again in a moment."
                : "We couldn't open the payment page right now. Please try again in a moment, or pay from your SpazaSure wallet."));
        }
        foreach (var order in createdOrders)
        {
            order.PaymentProviderReference = checkout.Reference;
            order.PaystackSplitCode = checkout.SplitCode;
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        var firstOrder = createdOrders[0];
        return Ok(ApiResponse<object>.Ok(new
        {
            orders = createdOrders.Select(order => new
            {
                order.Id,
                order.OrderNumber,
                order.Status,
                order.TotalAmount,
                supplierName = order.Supplier.CompanyName
            }),
            orderNumber = firstOrder.OrderNumber,
            paymentMethod,
            checkoutUrl = checkout.AuthorizationUrl,
            totalAmount = PaystackFeeCalculator.GrossUp(createdOrders.Sum(order => order.TotalAmount))
        }));
    }

    /// <summary>
    /// Called by the app when the shop comes back from Paystack: asks Paystack whether the order was
    /// paid, so it's confirmed straight away even if the webhook is late or missed.
    /// </summary>
    [HttpPost("confirm-payment")]
    public async Task<IActionResult> ConfirmPayment([FromBody] ConfirmPaymentRequest req)
    {
        var (shop, refusal) = await BuyerAsync();
        if (shop is null) return refusal!;
        var order = await db.Orders.FirstOrDefaultAsync(o => o.ShopId == shop.Id && o.OrderNumber == req.OrderNumber);
        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));
        if (order.PaymentStatus == "paid")
            return Ok(ApiResponse<object>.Ok(new { paid = true }));
        if (order.PaymentMethod != "paystack" || string.IsNullOrEmpty(order.PaymentProviderReference))
            return Ok(ApiResponse<object>.Ok(new { paid = false }));

        var paid = await paystackPayments.ConfirmOrdersAsync(db, events, order.PaymentProviderReference, HttpContext.RequestAborted);
        return Ok(ApiResponse<object>.Ok(new { paid }, paid
            ? "Payment confirmed. Your supplier has been notified."
            : "Paystack hasn't confirmed the payment yet. We'll update your order as soon as it does."));
    }

    /// <summary>
    /// A card order whose payment failed or was abandoned: opens a new Paystack checkout for it
    /// (and any other unpaid orders from the same checkout, which were paid together).
    /// </summary>
    [HttpPost("{id:guid}/pay")]
    public async Task<IActionResult> PayAgain(Guid id)
    {
        var (shop, refusal) = await BuyerAsync();
        if (shop is null) return refusal!;
        var order = await db.Orders.Include(o => o.Supplier)
            .FirstOrDefaultAsync(o => o.Id == id && o.ShopId == shop.Id);
        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));
        if (order.PaymentStatus == "paid")
            return Ok(ApiResponse<object>.Ok(new { paid = true, checkoutUrl = (string?)null }, "This order is already paid."));
        if (!AwaitingCardPayment(order))
            return BadRequest(ApiResponse.Fail("This order isn't waiting for a card payment."));

        // The last checkout may have gone through after all: never charge twice
        if (!string.IsNullOrEmpty(order.PaymentProviderReference) &&
            await paystackPayments.ConfirmOrdersAsync(db, events, order.PaymentProviderReference, HttpContext.RequestAborted))
            return Ok(ApiResponse<object>.Ok(new { paid = true, checkoutUrl = (string?)null }, "Your earlier payment went through. The order is paid."));

        var orders = string.IsNullOrEmpty(order.PaymentProviderReference)
            ? [order]
            : await db.Orders.Include(o => o.Supplier)
                .Where(o => o.ShopId == shop.Id && o.PaymentProviderReference == order.PaymentProviderReference)
                .ToListAsync();
        orders = orders.Where(AwaitingCardPayment).ToList();

        var reference = $"SPZ-{Guid.NewGuid():N}";
        OrderPaystackCheckout checkout;
        try
        {
            var splitCode = await splitPayments.CreateSplitAsync(orders, reference, HttpContext.RequestAborted);
            checkout = await paystackPayments.CreateCheckoutAsync(
                orders, PaymentEmail.For(shop.Email, shop.Phone, shop.UserId), reference, splitCode, HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            Console.Error.WriteLine($"[ShopOrders] Paystack retry failed for order {order.Id}: {ex.Message}");
            return StatusCode(StatusCodes.Status502BadGateway, ApiResponse.Fail(
                "We couldn't open the payment page right now. Please try again in a moment."));
        }
        foreach (var o in orders)
        {
            o.PaymentProviderReference = checkout.Reference;
            o.PaystackSplitCode = checkout.SplitCode;
        }
        await db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new
        {
            paid = false,
            orderNumber = order.OrderNumber,
            checkoutUrl = checkout.AuthorizationUrl,
            totalAmount = PaystackFeeCalculator.GrossUp(orders.Sum(o => o.TotalAmount)),
        }));
    }

    /// <summary>The shop cancels a card order it hasn't paid for. Nothing was taken, so nothing is refunded.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> CancelUnpaid(Guid id)
    {
        var (shop, refusal) = await BuyerAsync();
        if (shop is null) return refusal!;
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == id && o.ShopId == shop.Id);
        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));
        if (!AwaitingCardPayment(order))
            return BadRequest(ApiResponse.Fail("Only unpaid card orders can be cancelled here. For anything else, contact SpazaSure."));

        // Check Paystack first: a payment that went through can't be cancelled from the app
        if (!string.IsNullOrEmpty(order.PaymentProviderReference) &&
            await paystackPayments.ConfirmOrdersAsync(db, events, order.PaymentProviderReference, HttpContext.RequestAborted))
            return BadRequest(ApiResponse.Fail("This order was paid after all, so it can't be cancelled here. Contact SpazaSure if you need a refund."));

        var heldStock = OrderStock.Holds(order);
        order.Status = "cancelled";
        order.RejectionReason = "Cancelled by the shop before paying.";
        await OrderStock.SyncAsync(db, order, heldStock);
        await db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { order.Id, order.Status }, "Order cancelled."));
    }

    /// <summary>A card order still waiting for its payment, before the supplier has done anything with it.</summary>
    private static bool AwaitingCardPayment(Order order) =>
        order.PaymentMethod == "paystack" && order.PaymentStatus != "paid" && order.Status == "pending";

    /// <summary>
    /// Get all orders for the logged-in shop owner
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null)
    {
        var (shop, refusal) = await BuyerAsync();
        if (shop is null) return refusal!;

        var apiBase = PublicApi.Base(Request);
        var query = db.Orders
            .Include(o => o.Supplier)
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .Where(o => o.ShopId == shop.Id);

        if (!string.IsNullOrEmpty(status))
            query = query.Where(o => o.Status == status);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new
            {
                o.Id,
                o.OrderNumber,
                OrderNo = o.OrderNumber,
                o.ShopId,
                ShopName = o.Shop.ShopName,
                ShopAddress = o.Shop.Address,
                o.SupplierId,
                SupplierName = o.Supplier.CompanyName,
                o.GroupBuyId,
                o.GroupBuyParticipantId,
                IsGroupBuy = o.GroupBuyId.HasValue,
                // The shop's goods total, SpazaSure's fee included; shops never see it as a fee
                Subtotal = o.Subtotal + o.PlatformCommission,
                o.DeliveryFee,
                o.TotalAmount,
                Total = o.TotalAmount,
                o.Status,
                o.DeliveryType,
                Type = o.DeliveryType,
                o.DeliveryAddress,
                o.DeliveryLatitude,
                o.DeliveryLongitude,
                o.DeliveryDistanceKm,
                // The branch (warehouse) the order ships from, and the driver allocated to deliver it
                ShipsFrom = o.SupplierBranch != null ? o.SupplierBranch.Name : "Head office",
                DriverName = o.Driver != null ? o.Driver.FullName : null,
                // Shown to the driver on arrival; not needed once delivered or cancelled
                DeliveryCode = o.Status == "delivered" || o.Status == "cancelled" ? null : o.DeliveryCode,
                o.PaymentMethod,
                o.PaymentStatus,
                o.Notes,
                o.RejectionReason,
                o.CreatedAt,
                o.UpdatedAt,
                Products = o.Items.Select(i => new
                {
                    i.Id,
                    i.ProductId,
                    ProductName = i.Product.Name,
                    ProductImage = ProductImages.ForList(apiBase, i.ProductId, i.Product.Images.Length <= ProductImages.InlineLimit ? i.Product.Images : null, i.Product.Images.Length, i.Product.Images.Length - i.Product.Images.Replace("\"", "").Length),
                    i.Quantity,
                    UnitPrice = i.ShopUnitPrice,
                    Price = i.ShopUnitPrice,
                    LineTotal = i.ShopLineTotal
                }),
                Items = o.Items.Select(i => new
                {
                    i.Id,
                    i.ProductId,
                    ProductName = i.Product.Name,
                    ProductImage = ProductImages.ForList(apiBase, i.ProductId, i.Product.Images.Length <= ProductImages.InlineLimit ? i.Product.Images : null, i.Product.Images.Length, i.Product.Images.Length - i.Product.Images.Replace("\"", "").Length),
                    i.Quantity,
                    UnitPrice = i.ShopUnitPrice,
                    Price = i.ShopUnitPrice,
                    LineTotal = i.ShopLineTotal
                })
            })
            .ToListAsync();

        return Ok(ApiResponse<object>.Ok(new { total, page, pageSize, items }));
    }

    /// <summary>
    /// Get a single order by ID
    /// </summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var (shop, refusal) = await BuyerAsync();
        if (shop is null) return refusal!;

        var apiBase = PublicApi.Base(Request);
        var order = await db.Orders
            .Where(o => o.Id == id && o.ShopId == shop.Id)
            .Select(o => new
            {
                o.Id,
                o.OrderNumber,
                OrderNo = o.OrderNumber,
                o.ShopId,
                ShopName = o.Shop.ShopName,
                ShopAddress = o.Shop.Address,
                o.SupplierId,
                SupplierName = o.Supplier.CompanyName,
                o.GroupBuyId,
                o.GroupBuyParticipantId,
                IsGroupBuy = o.GroupBuyId.HasValue,
                // The shop's goods total, SpazaSure's fee included; shops never see it as a fee
                Subtotal = o.Subtotal + o.PlatformCommission,
                o.DeliveryFee,
                o.TotalAmount,
                Total = o.TotalAmount,
                o.Status,
                o.DeliveryType,
                Type = o.DeliveryType,
                o.DeliveryAddress,
                o.DeliveryLatitude,
                o.DeliveryLongitude,
                o.DeliveryDistanceKm,
                // The branch (warehouse) the order ships from, and the driver allocated to deliver it
                ShipsFrom = o.SupplierBranch != null ? o.SupplierBranch.Name : "Head office",
                DriverName = o.Driver != null ? o.Driver.FullName : null,
                DeliveryCode = o.Status == "delivered" || o.Status == "cancelled" ? null : o.DeliveryCode,
                o.PaymentMethod,
                o.PaymentStatus,
                o.Notes,
                o.RejectionReason,
                o.CreatedAt,
                o.UpdatedAt,
                Products = o.Items.Select(i => new
                {
                    i.Id,
                    i.ProductId,
                    ProductName = i.Product.Name,
                    ProductImage = ProductImages.ForList(apiBase, i.ProductId, i.Product.Images.Length <= ProductImages.InlineLimit ? i.Product.Images : null, i.Product.Images.Length, i.Product.Images.Length - i.Product.Images.Replace("\"", "").Length),
                    i.Quantity,
                    UnitPrice = i.ShopUnitPrice,
                    Price = i.ShopUnitPrice,
                    LineTotal = i.ShopLineTotal
                }),
                Items = o.Items.Select(i => new
                {
                    i.Id,
                    i.ProductId,
                    ProductName = i.Product.Name,
                    ProductImage = ProductImages.ForList(apiBase, i.ProductId, i.Product.Images.Length <= ProductImages.InlineLimit ? i.Product.Images : null, i.Product.Images.Length, i.Product.Images.Length - i.Product.Images.Replace("\"", "").Length),
                    i.Quantity,
                    UnitPrice = i.ShopUnitPrice,
                    Price = i.ShopUnitPrice,
                    LineTotal = i.ShopLineTotal
                })
            })
            .FirstOrDefaultAsync();

        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));

        return Ok(ApiResponse<object>.Ok(order));
    }

    /// <summary>
    /// Confirm delivery of an order (marks as "delivered"). Cash on delivery orders
    /// also need the delivery code the supplier hands over with the goods.
    /// </summary>
    [HttpPatch("{id:guid}/confirm-delivery")]
    public async Task<IActionResult> ConfirmDelivery(Guid id, [FromBody] ConfirmDeliveryRequest? req = null)
    {
        var (shop, refusal) = await BuyerAsync();
        if (shop is null) return refusal!;

        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == id && o.ShopId == shop.Id);
        if (order is null) return NotFound(ApiResponse.Fail("Order not found."));

        if (order.Status != "dispatched")
            return BadRequest(ApiResponse.Fail("Only dispatched orders can be confirmed as delivered."));

        // Cash orders: the driver confirms, after checking the shop's delivery code and taking the cash
        if (order.PaymentMethod == CashOnDelivery)
            return BadRequest(ApiResponse.Fail(
                "The driver confirms cash orders. Show them your delivery code once you've paid and have your goods."));

        order.Status = "delivered";
        order.DeliveredAt ??= DateTime.UtcNow;
        order.DeliveredBy ??= "shop";
        if (order.PaymentMethod == CashOnDelivery) order.PaymentStatus = "paid";
        await db.SaveChangesAsync();

        var supplierUserId = await db.Suppliers.Where(s => s.Id == order.SupplierId).Select(s => s.UserId).FirstOrDefaultAsync();
        events.PublishNotification(
            supplierId: supplierUserId.ToString(),
            type: "order",
            title: "Delivery confirmed",
            message: $"{shop.ShopName} confirmed order {order.OrderNumber} was delivered. Your payout for it is now scheduled.",
            referenceId: order.Id.ToString(),
            routingKey: "order.delivered");

        return Ok(ApiResponse<object>.Ok(new { order.Id, order.Status }));
    }
}

public record ConfirmDeliveryRequest(string? Code);

// ── Request DTOs ────────────────────────────────────────────────────────────

public record PlaceOrderRequest(
    string? DeliveryType,
    string? PaymentMethod,
    string? DeliveryAddress,
    List<PlaceOrderItemRequest> Items
);

public record PlaceOrderItemRequest(
    Guid ProductId,
    int Quantity,
    decimal UnitPrice
);

public record ConfirmPaymentRequest(string OrderNumber);

public record QuoteOrderRequest(List<PlaceOrderItemRequest>? Items, string? DeliveryType);
