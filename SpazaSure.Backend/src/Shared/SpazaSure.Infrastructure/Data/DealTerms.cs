using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// What a buyer must do to join a group buy. Shop deals: at least 10 items, the shop minimum order,
/// the group buy minimum number of shops, delivery priced by distance. Res deals (for one student
/// residence): as little as one item, no minimum order, a few students, and a small flat delivery
/// fee, since everything goes to the residence in one trip.
/// </summary>
public sealed record DealTerms(int MinItemsPerBuyer, int MinBuyers, decimal MinOrderAmount, decimal? FlatDeliveryFee, bool IsResDeal)
{
    /// <summary>"shops" or "students", for messages.</summary>
    public string Buyers => IsResDeal ? "students" : "shops";

    public static DealTerms For(GroupBuy groupBuy, PlatformRules rules) => groupBuy.ResidenceId is null
        ? new(GroupBuyPayments.MinPerShop, rules.GroupBuyMinShops, rules.MinOrderAmount, null, false)
        : new(1, rules.ResDealMinStudents, 0m, rules.ResDealDeliveryFee, true);
}
