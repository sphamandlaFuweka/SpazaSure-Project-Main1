using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Keeps product stock in step with orders. An order holds stock once it is committed: straight
/// away for wallet, cash-on-delivery and group-buy (invoice) orders, and once paid for Paystack
/// orders, so abandoned card checkouts don't lock stock. Cancelling gives the stock back, and
/// reinstating a cancelled order takes it again.
/// </summary>
public static class OrderStock
{
    public static bool Holds(Order order) =>
        order.Status != "cancelled" && (order.PaymentMethod != "paystack" || order.PaymentStatus == "paid");

    /// <summary>
    /// Call after changing an order's status or payment, passing whether it held stock before.
    /// Adjusts the products when that changed; the caller saves.
    /// </summary>
    /// <summary>A product an order needed more of than was left.</summary>
    public sealed record Shortfall(string ProductName, int Missing);

    /// <summary>
    /// Locks the products' rows until the current transaction ends and reloads them (with their
    /// branch stock), so two checkouts can't both take the last units. No-op for test databases.
    /// </summary>
    public static async Task LockAsync(SpazaSureDbContext db, IEnumerable<Product> products, CancellationToken ct = default)
    {
        var list = products.DistinctBy(p => p.Id).OrderBy(p => p.Id).ToList();
        if (list.Count == 0 || !db.Database.IsRelational()) return;
        var ids = list.Select(p => p.Id).ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM products WHERE id = ANY({ids}) ORDER BY id FOR UPDATE", ct);
        foreach (var product in list)
        {
            await db.Entry(product).ReloadAsync(ct);
            foreach (var row in product.BranchStock) await db.Entry(row).ReloadAsync(ct);
        }
    }

    /// <summary>
    /// Call after changing an order's status or payment, passing whether it held stock before.
    /// Adjusts the products when that changed; the caller saves. Returns what was short when the
    /// order took more than was left (e.g. a card order paid after the stock sold out).
    /// </summary>
    public static async Task<List<Shortfall>> SyncAsync(SpazaSureDbContext db, Order order, bool heldBefore, CancellationToken ct = default)
    {
        var shortfalls = new List<Shortfall>();
        var holdsNow = Holds(order);
        if (holdsNow == heldBefore) return shortfalls;

        var items = order.Items.Count > 0
            ? order.Items.ToList()
            : await db.OrderItems.Where(i => i.OrderId == order.Id).ToListAsync(ct);
        var productIds = items.Select(i => i.ProductId).Distinct().ToList();
        var products = await db.Products.Include(p => p.BranchStock)
            .Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        // Taking stock: hold the rows so nobody else takes the same units meanwhile
        if (holdsNow && db.Database.CurrentTransaction is not null) await LockAsync(db, products.Values, ct);
        // Stock comes from (and goes back to) the branch the order ships from
        foreach (var item in items)
        {
            if (!products.TryGetValue(item.ProductId, out var product)) continue;
            if (!holdsNow)
            {
                BranchStock.Return(product, order.SupplierBranchId, item.Quantity);
                continue;
            }
            var missing = BranchStock.Take(product, order.SupplierBranchId, item.Quantity);
            if (missing > 0) shortfalls.Add(new Shortfall(product.Name, missing));
        }
        return shortfalls;
    }
}
