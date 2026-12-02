using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;
using SpazaSure.UserService.Services;
using SpazaSure.Shared.Storage;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;

namespace SpazaSure.UserService.Controllers;

[ApiController]
[Route("api/shop/profile")]
[Authorize(Roles = "spaza_owner")]
public class ShopProfileController(SpazaSureDbContext db, IFileStorageService storage, EventPublisher events, AddressGeocodingSignal geocoding) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public record MarketingRequest(bool MarketingOptIn);

    /// <summary>Whether the owner agreed to news and offers by SMS.</summary>
    [HttpGet("marketing")]
    public async Task<IActionResult> GetMarketing()
    {
        var details = await db.SpazaShops.AsNoTracking().Where(s => s.UserId == UserId)
            .Select(s => new { s.RegistrationDetails }).FirstOrDefaultAsync();
        if (details is null) return NotFound(ApiResponse.Fail("Shop profile not found."));
        return Ok(ApiResponse<object>.Ok(new { marketingOptIn = MarketingConsent.ShopAgreed(details.RegistrationDetails) }));
    }

    /// <summary>Turns news and offers by SMS on or off. The change is recorded as consent or its withdrawal.</summary>
    [HttpPut("marketing")]
    public async Task<IActionResult> SetMarketing([FromBody] MarketingRequest req)
    {
        var shop = await db.SpazaShops.FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));
        MarketingConsent.SetShop(db, shop, req.MarketingOptIn, "app_settings", HttpContext?.Connection.RemoteIpAddress?.ToString());
        await db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { marketingOptIn = req.MarketingOptIn },
            req.MarketingOptIn ? "You'll get SpazaSure news and offers by SMS." : "You won't get news and offers by SMS."));
    }

    /// <summary>
    /// Get the logged-in spaza owner's profile
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetProfile()
    {
        var shop = await db.SpazaShops
            .Include(s => s.Documents)
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.UserId == UserId);

        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));

        var configuredFee = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == AdminSettingsController.OnboardingFeeKey)
            .Select(s => s.Value)
            .SingleOrDefaultAsync();
        var onboardingFeeAmount = decimal.TryParse(configuredFee, NumberStyles.Number,
            CultureInfo.InvariantCulture, out var parsedFee)
            ? parsedFee
            : AdminSettingsController.DefaultOnboardingFee;

        return Ok(ApiResponse<object>.Ok(new
        {
            shop.Id,
            shop.ShopName,
            shop.OwnerName,
            shop.OwnerIdNumber,
            shop.Phone,
            Email = shop.Email ?? shop.User?.Email ?? "",
            shop.Address,
            shop.City,
            shop.Province,
            shop.PostalCode,
            shop.Latitude,
            shop.Longitude,
            ProfilePhotoUrl = shop.User?.ProfilePhotoUrl,
            shop.Status,
            shop.ComplianceStatus,
            RegistrationDetails = shop.RegistrationDetails is null
                ? (JsonElement?)null
                : JsonSerializer.Deserialize<JsonElement>(shop.RegistrationDetails),
            shop.OnboardingFeePaid,
            OnboardingFeeAmount = onboardingFeeAmount,
            shop.RatingAvg,
            shop.RatingCount,
            JoinedAt = shop.CreatedAt,
            Documents = shop.Documents.Select(d => new
            {
                d.Id,
                d.DocType,
                DocUrl = SpazaSure.Shared.Helpers.PrivateFiles.Link(d.DocUrl),
                d.Status,
                d.ExpiryDate,
                d.RejectionNote,
                d.CheckStatus,
                d.CheckSummary
            })
        }));
    }

    /// <summary>
    /// Update shop profile details
    /// </summary>
    [HttpPatch]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateShopProfileRequest req)
    {
        var shop = await db.SpazaShops.FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));

        var hasLatitude = req.Latitude.HasValue;
        var hasLongitude = req.Longitude.HasValue;
        if (hasLatitude && (!double.IsFinite(req.Latitude!.Value) || req.Latitude < -90 || req.Latitude > 90))
            return BadRequest(ApiResponse.Fail("Latitude must be between -90 and 90."));
        if (hasLongitude && (!double.IsFinite(req.Longitude!.Value) || req.Longitude < -180 || req.Longitude > 180))
            return BadRequest(ApiResponse.Fail("Longitude must be between -180 and 180."));
        var addressError = SpazaSure.Shared.Helpers.AddressValidation.ValidateCoordinates(req.Latitude, req.Longitude);
        if (addressError is not null) return BadRequest(ApiResponse.Fail(addressError));
        if (req.Phone != null && SaValidation.NormalizePhone(req.Phone) is null)
            return BadRequest(ApiResponse.Fail("Enter a valid South African phone number, e.g. 082 123 4567."));
        if (req.IdNumber != null && !SaValidation.IsValidIdNumber(req.IdNumber))
            return BadRequest(ApiResponse.Fail("Enter a valid 13-digit South African ID number."));

        var addressChanged = (req.Address != null && req.Address != shop.Address)
            || (req.City != null && req.City != shop.City)
            || (req.Province != null && req.Province != shop.Province)
            || (req.PostalCode != null && req.PostalCode != shop.PostalCode);

        if (req.ShopName != null) shop.ShopName = req.ShopName;
        if (req.OwnerName != null) shop.OwnerName = req.OwnerName;
        if (req.IdNumber != null && SaValidation.NormalizeIdNumber(req.IdNumber) is var idNumber && idNumber != shop.OwnerIdNumber)
        {
            // The identity check confirmed the old ID number, so a new one has to be checked again.
            shop.OwnerIdNumber = idNumber;
            IdentityChecks.Reset(shop);
        }
        if (req.Phone != null) shop.Phone = req.Phone;
        if (req.Email != null) shop.Email = req.Email;
        if (req.Address != null) shop.Address = req.Address;
        if (req.City != null) shop.City = req.City;
        if (req.Province != null) shop.Province = req.Province;
        if (req.PostalCode != null) shop.PostalCode = req.PostalCode;
        if (hasLatitude) shop.Latitude = req.Latitude;
        if (hasLongitude) shop.Longitude = req.Longitude;
        if (addressChanged && !hasLatitude)
        {
            // New address typed without picking it on the map: look it up again
            shop.Latitude = null;
            shop.Longitude = null;
        }

        await db.SaveChangesAsync();
        if (shop.Latitude is null) geocoding.RequestRun();
        return Ok(ApiResponse<object>.Ok(new
        {
            shop.Latitude,
            shop.Longitude,
            Message = "Profile updated successfully."
        }));
    }

    /// <summary>
    /// Upload or replace the owner's profile picture
    /// </summary>
    [HttpPost("photo")]
    [RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> UploadPhoto(IFormFile file)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == UserId);
        if (user is null) return NotFound(ApiResponse.Fail("User not found."));

        var (url, error) = await SpazaSure.UserService.Services.ProfilePhotoUploader
            .SaveAsync(storage, user, file, HttpContext.RequestAborted);
        if (url is null) return BadRequest(ApiResponse.Fail(error!));

        await db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { profilePhotoUrl = url }, "Profile picture updated."));
    }

    /// <summary>
    /// Upload a compliance document (PDF, DOC, JPG, PNG)
    /// </summary>
    [HttpPost("documents")]
    [RequestSizeLimit(10_000_000)] // 10MB
    public async Task<IActionResult> UploadDocument([FromForm] string docType, IFormFile file)
    {
        if (file is null || file.Length == 0)
            return BadRequest(ApiResponse.Fail("No file provided."));

        var allowed = new[] { ".pdf", ".doc", ".docx", ".jpg", ".jpeg", ".png", ".webp" };
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!allowed.Contains(ext))
            return BadRequest(ApiResponse.Fail("File type not allowed. Accepted: PDF, DOC, DOCX, JPG, PNG, WEBP."));

        if (file.Length > 10 * 1024 * 1024)
            return BadRequest(ApiResponse.Fail("File must be under 10MB."));

        var shop = await db.SpazaShops.FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));

        var fileName = $"{docType}_{DateTime.UtcNow:yyyyMMddHHmmss}{ext}";
        var key = $"shop-docs/{shop.Id}/{fileName}";

        // Kept in memory for the automatic check against the profile, which runs after this request
        byte[] bytes;
        await using (var read = file.OpenReadStream())
        using (var buffer = new MemoryStream())
        {
            await read.CopyToAsync(buffer, HttpContext.RequestAborted);
            bytes = buffer.ToArray();
        }
        string docUrl;
        await using (var stream = new MemoryStream(bytes))
        {
            docUrl = await storage.SaveAsync(stream, key, file.ContentType, HttpContext.RequestAborted);
        }

        // Update or create document record
        var existing = await db.ShopDocuments
            .FirstOrDefaultAsync(d => d.ShopId == shop.Id && d.DocType == docType);

        var resubmitted = existing?.Status == "rejected";
        var replacedUrl = existing?.DocUrl;
        var document = existing ?? db.ShopDocuments.Add(new SpazaSure.Infrastructure.Entities.ShopDocument
        {
            ShopId = shop.Id,
            DocType = docType,
        }).Entity;
        document.DocUrl = docUrl;
        document.Status = "pending";
        document.RejectionNote = null;
        document.CheckStatus = "checking";
        document.CheckSummary = null;
        document.CheckDetails = null;
        document.CheckedAt = null;

        await db.SaveChangesAsync();
        var (documentId, uploadedName) = (document.Id, file.FileName);
        DocumentChecks.Queue(HttpContext?.RequestServices, c => c.CheckShopDocumentAsync(documentId, bytes, uploadedName));
        // Don't keep the replaced copy of someone's documents (POPIA s14: no longer than needed).
        if (!string.IsNullOrEmpty(replacedUrl) && replacedUrl != docUrl)
            await storage.DeleteAsync(replacedUrl, HttpContext.RequestAborted);
        await AdminAlerts.NotifyAdminsAsync(db, events, "compliance",
            resubmitted ? "Rejected document resubmitted" : "Document waiting for review",
            $"{shop.ShopName} {(resubmitted ? "re-uploaded" : "uploaded")} a {docType.Replace('_', ' ')} document.", shop.Id.ToString());
        return Ok(ApiResponse<object>.Ok(new { docType, docUrl = SpazaSure.Shared.Helpers.PrivateFiles.Link(docUrl), status = "pending", checkStatus = "checking" }));
    }

    /// <summary>
    /// Get all documents for the logged-in shop owner
    /// </summary>
    [HttpGet("documents")]
    public async Task<IActionResult> GetDocuments()
    {
        var shop = await db.SpazaShops.FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));

        var docs = await db.ShopDocuments
            .Where(d => d.ShopId == shop.Id)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new
            {
                d.Id,
                d.DocType,
                DocUrl = SpazaSure.Shared.Helpers.PrivateFiles.Link(d.DocUrl),
                d.Status,
                d.ExpiryDate,
                d.RejectionNote,
                // The automatic check against the profile, so the owner sees what to fix
                d.CheckStatus,
                d.CheckSummary,
                d.CreatedAt
            })
            .ToListAsync();

        return Ok(ApiResponse<object>.Ok(docs));
    }

    /// <summary>What customers said about the owner's shop. Reviewers stay anonymous, as on the customer side.</summary>
    [HttpGet("reviews")]
    public async Task<IActionResult> GetReviews()
    {
        var shop = await db.SpazaShops.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));

        var reviews = await db.ShopReviews.AsNoTracking()
            .Where(r => r.ShopId == shop.Id)
            .OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt)
            .Select(r => new { r.Id, r.Rating, r.Comment, r.CreatedAt, r.UpdatedAt, r.OwnerReply, r.OwnerRepliedAt })
            .ToListAsync();

        return Ok(ApiResponse<object>.Ok(new
        {
            Average = reviews.Count == 0 ? 0m : Math.Round((decimal)reviews.Average(r => r.Rating), 2),
            reviews.Count,
            // Count per star, 5 down to 1
            Breakdown = Enumerable.Range(1, 5).Reverse()
                .Select(stars => new { Stars = stars, Count = reviews.Count(r => r.Rating == stars) })
                .ToList(),
            Reviews = reviews,
        }));
    }

    /// <summary>The owner's public answer to a review; an empty reply removes it. The reviewer is told.</summary>
    [HttpPut("reviews/{id:guid}/reply")]
    public async Task<IActionResult> ReplyToReview(Guid id, [FromBody] ReviewReplyRequest req)
    {
        var shop = await db.SpazaShops.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == UserId);
        if (shop is null) return NotFound(ApiResponse.Fail("Shop profile not found."));
        var review = await db.ShopReviews.FirstOrDefaultAsync(r => r.Id == id && r.ShopId == shop.Id);
        if (review is null) return NotFound(ApiResponse.Fail("Review not found."));

        var reply = req.Reply?.Trim();
        if (reply?.Length > 1000) return BadRequest(ApiResponse.Fail("Keep your reply under 1,000 characters."));
        var isNew = string.IsNullOrEmpty(review.OwnerReply);
        review.OwnerReply = string.IsNullOrEmpty(reply) ? null : reply;
        review.OwnerRepliedAt = review.OwnerReply is null ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();

        if (review.OwnerReply is not null && isNew)
            events.PublishNotification(
                supplierId: review.ReviewerUserId.ToString(),
                type: "system",
                title: $"{shop.ShopName} replied to your review",
                message: review.OwnerReply,
                priority: "normal",
                referenceId: shop.Id.ToString(),
                routingKey: "notification.review_reply");
        return Ok(ApiResponse<object>.Ok(
            new { review.Id, review.OwnerReply, review.OwnerRepliedAt },
            review.OwnerReply is null ? "Reply removed." : "Reply posted."));
    }
}

public record UpdateShopProfileRequest(
    string? ShopName, string? OwnerName, string? Phone, string? Email,
    string? Address, string? City, string? Province, string? PostalCode,
    double? Latitude = null, double? Longitude = null, string? IdNumber = null
);

public record ReviewReplyRequest(string? Reply);
