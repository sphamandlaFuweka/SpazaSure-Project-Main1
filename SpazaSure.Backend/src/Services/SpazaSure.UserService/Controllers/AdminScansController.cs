using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Models;

namespace SpazaSure.UserService.Controllers;

/// <summary>
/// Every product check people made (barcodes, QR and typed codes, packaging photos) and what
/// SpazaSure found, newest first, with a summary for the chosen period.
/// </summary>
[ApiController]
[Route("api/admin/scans")]
[Authorize(Roles = "admin")]
public class AdminScansController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] string? method = null,
        [FromQuery] string? risk = null,
        [FromQuery] string? role = null,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var period = db.ScanRecords.AsNoTracking();
        if (from is { } start) period = period.Where(s => s.CreatedAt >= start);
        if (to is { } end) period = period.Where(s => s.CreatedAt < end);

        var query = period;
        if (!string.IsNullOrWhiteSpace(method)) query = query.Where(s => s.Method == method);
        if (!string.IsNullOrWhiteSpace(risk)) query = query.Where(s => s.RiskLevel == risk);
        if (!string.IsNullOrWhiteSpace(role)) query = query.Where(s => s.Role == role);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(s =>
                (s.Code != null && s.Code.ToLower().Contains(term)) ||
                (s.ProductName != null && s.ProductName.ToLower().Contains(term)) ||
                (s.User != null && s.User.Phone != null && s.User.Phone.Contains(term)));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(s => s.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(s => new
            {
                s.Id,
                s.CreatedAt,
                s.Method,
                s.Code,
                s.ProductId,
                s.ProductName,
                s.Source,
                s.Verdict,
                s.RiskLevel,
                s.Role,
                s.Latitude,
                s.Longitude,
                s.UserId,
                // Who scanned: a shop's name, a shopper's name, or the phone number
                Person = s.User == null ? null
                    : s.User.SpazaShop != null ? s.User.SpazaShop.ShopName
                    : s.User.CustomerProfile != null ? (s.User.CustomerProfile.FirstName + " " + s.User.CustomerProfile.LastName).Trim()
                    : s.User.Supplier != null ? s.User.Supplier.CompanyName
                    : s.User.Phone ?? s.User.Email,
            })
            .ToListAsync(ct);

        // The whole period, before the filters, so the cards don't change while browsing
        var byRisk = await period.GroupBy(s => s.RiskLevel ?? "unknown")
            .Select(g => new { risk = g.Key, count = g.Count() }).ToListAsync(ct);
        var byMethod = await period.GroupBy(s => s.Method)
            .Select(g => new { method = g.Key, count = g.Count() }).ToListAsync(ct);
        var topProducts = await period.Where(s => s.ProductName != null)
            .GroupBy(s => s.ProductName!)
            .Select(g => new { name = g.Key, count = g.Count(), highRisk = g.Count(s => s.RiskLevel == "high") })
            .OrderByDescending(g => g.count).Take(5).ToListAsync(ct);
        var people = await period.Where(s => s.UserId != null).Select(s => s.UserId).Distinct().CountAsync(ct);

        return Ok(ApiResponse<object>.Ok(new
        {
            total,
            page,
            pageSize,
            items,
            summary = new
            {
                scans = await period.CountAsync(ct),
                people,
                byRisk,
                byMethod,
                topProducts,
            },
        }));
    }
}
