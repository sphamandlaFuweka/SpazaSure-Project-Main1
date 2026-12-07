using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Models;
using SpazaSure.Shared.Helpers;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.UserService.Controllers;

/// <summary>
/// Anyone can check a shop's sticker: scan its QR code or type its shop number. Only
/// public information is returned (shop name, area and whether it is verified).
/// </summary>
[ApiController]
[Route("api/public/shops")]
[AllowAnonymous]
public class PublicShopVerificationController(SpazaSureDbContext db) : ControllerBase
{
    /// <summary>
    /// Finds a shop by its shop number (SS482913, 482913, the sticker's link) or by the shop's
    /// phone number (082 123 4567, +27 82 123 4567).
    /// </summary>
    [HttpGet("{code}")]
    public async Task<IActionResult> Verify(string code)
    {
        var shops = db.SpazaShops.AsNoTracking().Include(s => s.Documents);
        SpazaShop? shop;
        var shopCode = ShopVerification.Normalize(code);
        if (shopCode is not null)
        {
            shop = await shops.FirstOrDefaultAsync(s => s.ShopCode == shopCode);
            if (shop is null)
                return NotFound(ApiResponse.Fail($"There is no SpazaSure shop with number {shopCode}."));
        }
        else if (SaValidation.NormalizePhone(Uri.UnescapeDataString(code)) is { } phone)
        {
            // Phones are saved as typed at sign-up, so match the common forms
            var national = phone[3..];
            string[] forms = [phone, "0" + national, "27" + national];
            // Only spaza shops: shoppers' and students' accounts are never shown
            shop = await shops
                .Where(s => s.AccountType == ShopAccountTypes.Shop)
                .Where(s => forms.Contains(s.Phone) || forms.Contains(s.User.Phone))
                .OrderByDescending(s => s.Status == "verified").ThenBy(s => s.CreatedAt)
                .FirstOrDefaultAsync();
            if (shop is null)
                return NotFound(ApiResponse.Fail("There is no SpazaSure shop with that phone number."));
        }
        else
        {
            return BadRequest(ApiResponse.Fail(
                "Type the shop number from the sticker (like SS482913) or the shop's phone number (like 082 123 4567)."));
        }
        shopCode = shop.ShopCode ?? "-";

        var result = ShopVerification.Evaluate(shop, shop.Documents, DateOnly.FromDateTime(DateTime.UtcNow));
        return Ok(ApiResponse<object>.Ok(new
        {
            shopNumber = shopCode,
            shopName = shop.ShopName,
            area = string.Join(", ", new[] { shop.City, shop.Province }.Where(x => !string.IsNullOrWhiteSpace(x))),
            // No street address: many spaza shops are in the owner's home
            verified = result.Verified,
            message = result.Summary,
            validUntil = result.ValidUntil,
            ratingAvg = shop.RatingCount > 0 ? shop.RatingAvg : (decimal?)null,
            ratingCount = shop.RatingCount,
            memberSince = shop.CreatedAt,
            checkedAt = DateTime.UtcNow,
        }));
    }
}

/// <summary>The signed-in shop's own number, QR link and what it still needs for the green sticker.</summary>
[ApiController]
[Route("api/shop/profile/verification")]
[Authorize(Roles = "spaza_owner")]
public class ShopVerificationController(SpazaSureDbContext db) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var shop = await db.SpazaShops.Include(s => s.Documents).FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop not found."));

        if (string.IsNullOrEmpty(shop.ShopCode))
        {
            await ShopVerification.EnsureCodeAsync(db, shop);
            await db.SaveChangesAsync();
        }

        var result = ShopVerification.Evaluate(shop, shop.Documents, DateOnly.FromDateTime(DateTime.UtcNow));
        return Ok(ApiResponse<object>.Ok(new
        {
            shopNumber = shop.ShopCode,
            shopName = shop.ShopName,
            verifyUrl = ShopVerification.VerifyUrl(shop.ShopCode!),
            verified = result.Verified,
            message = result.Verified
                ? "Your shop is SpazaSure Verified. Display your green sticker so customers can check it."
                : "Complete the items below to get your green SpazaSure Verified sticker.",
            outstanding = result.Outstanding,
            validUntil = result.ValidUntil,
        }));
    }
}
