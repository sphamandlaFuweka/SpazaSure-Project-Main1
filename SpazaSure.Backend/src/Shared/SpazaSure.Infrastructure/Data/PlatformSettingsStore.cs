using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Admin-configurable platform rules, stored as key/value rows in platform_settings.
/// Every default matches the behaviour the platform had before these became configurable.
/// </summary>
public sealed record PlatformRules
{
    /// <summary>Delivery fee per supplier for "standard" orders (R).</summary>
    public decimal StandardDeliveryFee { get; init; } = 150m;
    /// <summary>Delivery fee per supplier for "express" orders (R). Pickup is always free.</summary>
    public decimal ExpressDeliveryFee { get; init; } = 250m;
    /// <summary>
    /// Normal orders: rate per km from the shipping branch to the shop (R). A shop pays this when it
    /// comes to more than the standard fee, so far-away deliveries cost what they really cost.
    /// </summary>
    public decimal DeliveryPerKmRate { get; init; } = 8m;
    /// <summary>Group buys: base delivery fee (R) plus a rate per km.</summary>
    public decimal GroupBuyBaseDeliveryFee { get; init; } = 50m;
    public decimal GroupBuyPerKmRate { get; init; } = 8m;
    /// <summary>
    /// SpazaSure's fee: % added to the supplier's price for every supplier, whatever their plan.
    /// Shops never see it as a fee; it is built into the prices they are shown (see ShopPricing).
    /// </summary>
    public decimal PlatformFeePercent { get; init; } = 5m;
    /// <summary>Extra % added on top of the platform fee, also built into shop prices. 0 = off.</summary>
    public decimal ShopServiceFeePercent { get; init; } = 0m;
    /// <summary>Days after delivery before a supplier's payout becomes available.</summary>
    public int PayoutDelayDays { get; init; } = 3;
    /// <summary>Furthest a shop can be from a supplier (km, straight line) to see and order from it. Same province is also required.</summary>
    public decimal SupplierReachKm { get; init; } = 50m;
    /// <summary>When on, shops and suppliers see a maintenance message; admins keep working.</summary>
    public bool MaintenanceMode { get; init; } = false;
    public string MaintenanceMessage { get; init; } = DefaultMaintenanceMessage;
    /// <summary>When on, new suppliers stay hidden from shops until an admin verifies them.</summary>
    public bool RequireSupplierApproval { get; init; } = true;
    /// <summary>When on, products from verified suppliers go live without admin review.</summary>
    public bool AutoApproveVerifiedSupplierProducts { get; init; } = false;
    /// <summary>When on, shops can choose to pay in cash on delivery; SpazaSure collects the cash and pays the supplier as usual.</summary>
    public bool CashOnDeliveryEnabled { get; init; } = true;
    /// <summary>Largest checkout total (R) allowed as cash on delivery, to limit cash-handling risk. 0 = no limit.</summary>
    public decimal CashOnDeliveryMaxOrderTotal { get; init; } = 5000m;
    /// <summary>
    /// Smallest order a shop may place with one supplier (R, products only, delivery not counted).
    /// Applies to group buys too. 0 = no minimum.
    /// </summary>
    public decimal MinOrderAmount { get; init; } = 2000m;
    /// <summary>Fewest shops a group buy must have before the supplier can accept it.</summary>
    public int GroupBuyMinShops { get; init; } = 3;
    /// <summary>Students that must join a res deal before the supplier can accept it.</summary>
    public int ResDealMinStudents { get; init; } = 5;
    /// <summary>What each student pays for delivery in a res deal: it all goes to the residence in one trip.</summary>
    public decimal ResDealDeliveryFee { get; init; } = 10m;
    /// <summary>
    /// Bulk Buyer shoppers pay the shop price plus this % (so spaza shops keep a price advantage).
    /// SpazaSure keeps the difference, like its platform fee.
    /// </summary>
    public decimal BulkBuyerMarkupPercent { get; init; } = 10m;
    /// <summary>Smallest order a Bulk Buyer shopper may place with one supplier (R, products only, delivery not counted).</summary>
    public decimal BulkBuyerMinOrderAmount { get; init; } = 1000m;
    /// <summary>Smallest order a student may place with one supplier; lower, since their orders share a residence delivery run.</summary>
    public decimal StudentMinOrderAmount { get; init; } = 150m;
    /// <summary>SpazaSure's bank account that shops deposit into to top up their wallet.</summary>
    public string DepositBankName { get; init; } = "Capitec Business";
    public string DepositAccountHolder { get; init; } = "GEOTX PTY LTD";
    public string DepositAccountNumber { get; init; } = "10551015752";
    public string DepositBranchCode { get; init; } = "450105";
    /// <summary>
    /// The newest app build in the stores (the number after "+" in the version, e.g. 32). People on an
    /// older build are asked to update; they can choose "Later". 0 = don't ask.
    /// </summary>
    public int LatestAppBuild { get; init; } = 0;
    /// <summary>The oldest build still allowed. Older builds must update before they can carry on. 0 = none.</summary>
    public int MinimumAppBuild { get; init; } = 0;
    /// <summary>Optional words shown in the update prompt, e.g. what's new.</summary>
    public string AppUpdateMessage { get; init; } = "";

    public const string DefaultMaintenanceMessage =
        "SpazaSure is undergoing scheduled maintenance. Please try again shortly.";

    /// <summary>Returns an error message if any value is out of range, otherwise null.</summary>
    public string? Validate()
    {
        if (LatestAppBuild is < 0 or > 100_000 || MinimumAppBuild is < 0 or > 100_000)
            return "App build numbers must be between 0 and 100,000.";
        if (MinimumAppBuild > 0 && LatestAppBuild > 0 && MinimumAppBuild > LatestAppBuild)
            return "The minimum app build can't be newer than the latest app build.";
        if ((AppUpdateMessage ?? "").Length > 300) return "Keep the update message under 300 characters.";
        if (StandardDeliveryFee is < 0 or > 5000) return "Standard delivery fee must be between R0 and R5,000.";
        if (ExpressDeliveryFee is < 0 or > 5000) return "Express delivery fee must be between R0 and R5,000.";
        if (GroupBuyBaseDeliveryFee is < 0 or > 5000) return "Group-buy base delivery fee must be between R0 and R5,000.";
        if (DeliveryPerKmRate is < 0 or > 500) return "Delivery rate per km must be between R0 and R500.";
        if (GroupBuyPerKmRate is < 0 or > 500) return "Group-buy rate per km must be between R0 and R500.";
        if (PlatformFeePercent is < 0 or > 30) return "Platform fee must be between 0% and 30%.";
        if (ShopServiceFeePercent is < 0 or > 20) return "Shop service fee must be between 0% and 20%.";
        if (PayoutDelayDays is < 0 or > 60) return "Payout delay must be between 0 and 60 days.";
        if (SupplierReachKm is < 1 or > 2000) return "Supplier reach must be between 1 and 2,000 km.";
        if (CashOnDeliveryMaxOrderTotal is < 0 or > 1000000) return "Cash on delivery limit must be between R0 and R1,000,000.";
        if (MinOrderAmount is < 0 or > 1000000) return "Minimum order must be between R0 and R1,000,000.";
        if (GroupBuyMinShops is < 1 or > 100) return "Group buy minimum shops must be between 1 and 100.";
        if (ResDealMinStudents is < 1 or > 500) return "Res deal minimum students must be between 1 and 500.";
        if (ResDealDeliveryFee is < 0 or > 1000) return "Res deal delivery fee must be between R0 and R1,000.";
        if (BulkBuyerMarkupPercent is < 0 or > 50) return "Bulk Buyer markup must be between 0% and 50%.";
        if (BulkBuyerMinOrderAmount is < 0 or > 1000000) return "Bulk Buyer minimum order must be between R0 and R1,000,000.";
        if (StudentMinOrderAmount is < 0 or > 1000000) return "Student minimum order must be between R0 and R1,000,000.";
        if (string.IsNullOrWhiteSpace(MaintenanceMessage) || MaintenanceMessage.Length > 300)
            return "Maintenance message must be between 1 and 300 characters.";
        if (string.IsNullOrWhiteSpace(DepositBankName) || DepositBankName.Length > 80) return "Enter the deposit bank name (up to 80 characters).";
        if (string.IsNullOrWhiteSpace(DepositAccountHolder) || DepositAccountHolder.Length > 120) return "Enter the deposit account holder (up to 120 characters).";
        if (!IsDigits(DepositAccountNumber, 6, 16)) return "Deposit account number must be 6 to 16 digits.";
        if (!IsDigits(DepositBranchCode, 4, 8)) return "Deposit branch code must be 4 to 8 digits.";
        return null;
    }

    private static bool IsDigits(string? value, int min, int max) =>
        value is not null && value.Length >= min && value.Length <= max && value.All(char.IsAsciiDigit);
}

public static class PlatformSettingsStore
{
    public const string StandardDeliveryFeeKey = "delivery_fee_standard";
    public const string ExpressDeliveryFeeKey = "delivery_fee_express";
    public const string GroupBuyBaseDeliveryFeeKey = "group_buy_delivery_base_fee";
    public const string GroupBuyPerKmRateKey = "group_buy_delivery_per_km";
    public const string DeliveryPerKmRateKey = "delivery_per_km";
    public const string PlatformFeePercentKey = "platform_fee_percent";
    public const string ShopServiceFeePercentKey = "shop_service_fee_percent";
    public const string PayoutDelayDaysKey = "payout_delay_days";
    public const string SupplierReachKmKey = "supplier_reach_km";
    public const string MaintenanceModeKey = "maintenance_mode";
    public const string MaintenanceMessageKey = "maintenance_message";
    public const string RequireSupplierApprovalKey = "require_supplier_approval";
    public const string AutoApproveProductsKey = "auto_approve_verified_supplier_products";
    public const string CashOnDeliveryEnabledKey = "cash_on_delivery_enabled";
    public const string CashOnDeliveryMaxOrderTotalKey = "cash_on_delivery_max_order_total";
    public const string MinOrderAmountKey = "min_order_amount";
    public const string GroupBuyMinShopsKey = "group_buy_min_shops";
    public const string ResDealMinStudentsKey = "res_deal_min_students";
    public const string ResDealDeliveryFeeKey = "res_deal_delivery_fee";
    public const string BulkBuyerMarkupPercentKey = "bulk_buyer_markup_percent";
    public const string BulkBuyerMinOrderAmountKey = "bulk_buyer_min_order_amount";
    public const string StudentMinOrderAmountKey = "student_min_order_amount";
    public const string DepositBankNameKey = "deposit_bank_name";
    public const string DepositAccountHolderKey = "deposit_account_holder";
    public const string DepositAccountNumberKey = "deposit_account_number";
    public const string DepositBranchCodeKey = "deposit_branch_code";
    public const string LatestAppBuildKey = "latest_app_build";
    public const string MinimumAppBuildKey = "minimum_app_build";
    public const string AppUpdateMessageKey = "app_update_message";

    public static async Task<PlatformRules> LoadAsync(SpazaSureDbContext db, CancellationToken ct = default)
    {
        var values = await db.PlatformSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var d = new PlatformRules();
        return new PlatformRules
        {
            StandardDeliveryFee = Dec(values, StandardDeliveryFeeKey, d.StandardDeliveryFee),
            ExpressDeliveryFee = Dec(values, ExpressDeliveryFeeKey, d.ExpressDeliveryFee),
            GroupBuyBaseDeliveryFee = Dec(values, GroupBuyBaseDeliveryFeeKey, d.GroupBuyBaseDeliveryFee),
            GroupBuyPerKmRate = Dec(values, GroupBuyPerKmRateKey, d.GroupBuyPerKmRate),
            DeliveryPerKmRate = Dec(values, DeliveryPerKmRateKey, d.DeliveryPerKmRate),
            PlatformFeePercent = Dec(values, PlatformFeePercentKey, d.PlatformFeePercent),
            ShopServiceFeePercent = Dec(values, ShopServiceFeePercentKey, d.ShopServiceFeePercent),
            PayoutDelayDays = values.TryGetValue(PayoutDelayDaysKey, out var days) && int.TryParse(days, out var n) ? n : d.PayoutDelayDays,
            SupplierReachKm = Dec(values, SupplierReachKmKey, d.SupplierReachKm),
            MaintenanceMode = Bool(values, MaintenanceModeKey, d.MaintenanceMode),
            MaintenanceMessage = values.TryGetValue(MaintenanceMessageKey, out var msg) && !string.IsNullOrWhiteSpace(msg) ? msg : d.MaintenanceMessage,
            RequireSupplierApproval = Bool(values, RequireSupplierApprovalKey, d.RequireSupplierApproval),
            AutoApproveVerifiedSupplierProducts = Bool(values, AutoApproveProductsKey, d.AutoApproveVerifiedSupplierProducts),
            CashOnDeliveryEnabled = Bool(values, CashOnDeliveryEnabledKey, d.CashOnDeliveryEnabled),
            CashOnDeliveryMaxOrderTotal = Dec(values, CashOnDeliveryMaxOrderTotalKey, d.CashOnDeliveryMaxOrderTotal),
            MinOrderAmount = Dec(values, MinOrderAmountKey, d.MinOrderAmount),
            GroupBuyMinShops = values.TryGetValue(GroupBuyMinShopsKey, out var minShops) && int.TryParse(minShops, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shops) ? shops : d.GroupBuyMinShops,
            ResDealMinStudents = values.TryGetValue(ResDealMinStudentsKey, out var minStudents) && int.TryParse(minStudents, NumberStyles.Integer, CultureInfo.InvariantCulture, out var students) ? students : d.ResDealMinStudents,
            ResDealDeliveryFee = Dec(values, ResDealDeliveryFeeKey, d.ResDealDeliveryFee),
            BulkBuyerMarkupPercent = Dec(values, BulkBuyerMarkupPercentKey, d.BulkBuyerMarkupPercent),
            BulkBuyerMinOrderAmount = Dec(values, BulkBuyerMinOrderAmountKey, d.BulkBuyerMinOrderAmount),
            StudentMinOrderAmount = Dec(values, StudentMinOrderAmountKey, d.StudentMinOrderAmount),
            DepositBankName = Str(values, DepositBankNameKey, d.DepositBankName),
            DepositAccountHolder = Str(values, DepositAccountHolderKey, d.DepositAccountHolder),
            DepositAccountNumber = Str(values, DepositAccountNumberKey, d.DepositAccountNumber),
            DepositBranchCode = Str(values, DepositBranchCodeKey, d.DepositBranchCode),
            LatestAppBuild = values.TryGetValue(LatestAppBuildKey, out var latest) && int.TryParse(latest, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : d.LatestAppBuild,
            MinimumAppBuild = values.TryGetValue(MinimumAppBuildKey, out var minimum) && int.TryParse(minimum, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : d.MinimumAppBuild,
            AppUpdateMessage = values.TryGetValue(AppUpdateMessageKey, out var updateMessage) ? updateMessage : d.AppUpdateMessage,
        };
    }

    public static async Task SaveAsync(SpazaSureDbContext db, PlatformRules rules, CancellationToken ct = default)
    {
        var updates = new Dictionary<string, string>
        {
            [StandardDeliveryFeeKey] = Fmt(rules.StandardDeliveryFee),
            [ExpressDeliveryFeeKey] = Fmt(rules.ExpressDeliveryFee),
            [GroupBuyBaseDeliveryFeeKey] = Fmt(rules.GroupBuyBaseDeliveryFee),
            [GroupBuyPerKmRateKey] = Fmt(rules.GroupBuyPerKmRate),
            [DeliveryPerKmRateKey] = Fmt(rules.DeliveryPerKmRate),
            [PlatformFeePercentKey] = Fmt(rules.PlatformFeePercent),
            [ShopServiceFeePercentKey] = Fmt(rules.ShopServiceFeePercent),
            [PayoutDelayDaysKey] = rules.PayoutDelayDays.ToString(CultureInfo.InvariantCulture),
            [SupplierReachKmKey] = Fmt(rules.SupplierReachKm),
            [MaintenanceModeKey] = rules.MaintenanceMode ? "true" : "false",
            [MaintenanceMessageKey] = rules.MaintenanceMessage.Trim(),
            [RequireSupplierApprovalKey] = rules.RequireSupplierApproval ? "true" : "false",
            [AutoApproveProductsKey] = rules.AutoApproveVerifiedSupplierProducts ? "true" : "false",
            [CashOnDeliveryEnabledKey] = rules.CashOnDeliveryEnabled ? "true" : "false",
            [CashOnDeliveryMaxOrderTotalKey] = Fmt(rules.CashOnDeliveryMaxOrderTotal),
            [MinOrderAmountKey] = Fmt(rules.MinOrderAmount),
            [GroupBuyMinShopsKey] = rules.GroupBuyMinShops.ToString(CultureInfo.InvariantCulture),
            [ResDealMinStudentsKey] = rules.ResDealMinStudents.ToString(CultureInfo.InvariantCulture),
            [ResDealDeliveryFeeKey] = Fmt(rules.ResDealDeliveryFee),
            [BulkBuyerMarkupPercentKey] = Fmt(rules.BulkBuyerMarkupPercent),
            [BulkBuyerMinOrderAmountKey] = Fmt(rules.BulkBuyerMinOrderAmount),
            [StudentMinOrderAmountKey] = Fmt(rules.StudentMinOrderAmount),
            [DepositBankNameKey] = rules.DepositBankName.Trim(),
            [DepositAccountHolderKey] = rules.DepositAccountHolder.Trim(),
            [DepositAccountNumberKey] = rules.DepositAccountNumber.Trim(),
            [DepositBranchCodeKey] = rules.DepositBranchCode.Trim(),
            [LatestAppBuildKey] = rules.LatestAppBuild.ToString(CultureInfo.InvariantCulture),
            [MinimumAppBuildKey] = rules.MinimumAppBuild.ToString(CultureInfo.InvariantCulture),
            [AppUpdateMessageKey] = (rules.AppUpdateMessage ?? "").Trim(),
        };
        var existing = await db.PlatformSettings.Where(s => updates.Keys.Contains(s.Key)).ToListAsync(ct);
        foreach (var (key, value) in updates)
        {
            var row = existing.FirstOrDefault(s => s.Key == key);
            if (row is null) db.PlatformSettings.Add(new PlatformSetting { Key = key, Value = value });
            else { row.Value = value; row.UpdatedAt = DateTime.UtcNow; }
        }
        await db.SaveChangesAsync(ct);
    }

    private static string Fmt(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static decimal Dec(Dictionary<string, string> v, string key, decimal fallback) =>
        v.TryGetValue(key, out var s) && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : fallback;

    private static string Str(Dictionary<string, string> v, string key, string fallback) =>
        v.TryGetValue(key, out var s) && !string.IsNullOrWhiteSpace(s) ? s : fallback;

    private static bool Bool(Dictionary<string, string> v, string key, bool fallback) =>
        v.TryGetValue(key, out var s) && bool.TryParse(s, out var b) ? b : fallback;
}
