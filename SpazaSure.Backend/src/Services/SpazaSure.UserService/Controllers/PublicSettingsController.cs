using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Models;

namespace SpazaSure.UserService.Controllers;

/// <summary>
/// Settings the apps need before checkout (so displayed totals match what is charged)
/// and that the gateway uses for maintenance mode. Contains nothing sensitive.
/// </summary>
[ApiController]
[Route("api/settings/public")]
[AllowAnonymous]
public class PublicSettingsController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var rules = await PlatformSettingsStore.LoadAsync(db);
        return Ok(ApiResponse<object>.Ok(new
        {
            rules.StandardDeliveryFee,
            rules.ExpressDeliveryFee,
            pickupDeliveryFee = 0m,
            rules.ShopServiceFeePercent,
            rules.CashOnDeliveryEnabled,
            rules.CashOnDeliveryMaxOrderTotal,
            rules.MinOrderAmount,
            rules.BulkBuyerMinOrderAmount,
            rules.GroupBuyMinShops,
            rules.MaintenanceMode,
            rules.MaintenanceMessage,
            // The app compares its own build number with these to ask people to update
            appUpdate = new
            {
                latestBuild = rules.LatestAppBuild,
                minimumBuild = rules.MinimumAppBuild,
                message = string.IsNullOrWhiteSpace(rules.AppUpdateMessage) ? null : rules.AppUpdateMessage.Trim(),
                androidUrl = "https://play.google.com/store/apps/details?id=com.spazasure.spazasure_app",
                iosUrl = "https://apps.apple.com/za/app/spazasure/id6842252795",
            },
        }));
    }
}
