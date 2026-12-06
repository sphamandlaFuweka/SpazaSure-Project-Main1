using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Shared.Models;
using SpazaSure.UserService.Services;

namespace SpazaSure.UserService.Controllers;

/// <summary>
/// Account statements as PDF: orders placed with SpazaSure and wallet movements for a period.
/// Shops use the wallet route, Bulk Buyer shoppers their account route. The app asks for a link
/// (signed, 30 minutes) and opens it in the phone's browser to save or share the PDF.
/// </summary>
[ApiController]
[Route("api/shop/wallet/statement")]
[Route("api/customer/bulk/account/statement")]
[Authorize(Roles = "spaza_owner,customer")]
public class StatementController(SpazaSureDbContext db, StatementLinks links) : ControllerBase
{
    /// <summary>A link to the statement PDF for [from, to] (South African dates, both included).</summary>
    [HttpGet("link")]
    public async Task<IActionResult> Link([FromQuery] DateOnly from, [FromQuery] DateOnly to)
    {
        if (PeriodProblem(from, to) is { } problem) return BadRequest(ApiResponse.Fail(problem));
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var shop = await db.SpazaShops.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId);
        if (shop is null) return NotFound(ApiResponse.Fail("No account with orders was found."));
        // The PDF route lives under the same prefix the app called; the app adds its own "/api"
        var basePath = Request.Path.Value!.ToLowerInvariant().Contains("/customer/")
            ? "/customer/bulk/account/statement" : "/shop/wallet/statement";
        return Ok(ApiResponse<object>.Ok(new { Path = $"{basePath}/pdf/{shop.Id}?{links.Query(shop.Id, from, to)}" }));
    }

    [AllowAnonymous]
    [HttpGet("pdf/{shopId:guid}")]
    public async Task<IActionResult> Pdf(Guid shopId, [FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] long exp, [FromQuery] string? sig, CancellationToken ct)
    {
        if (!links.IsValid(shopId, from, to, exp, sig))
            return Unauthorized(ApiResponse.Fail("This link has expired. Download the statement again from the app."));
        var shop = await db.SpazaShops.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shopId, ct);
        if (shop is null) return NotFound(ApiResponse.Fail("Account not found."));
        var statement = await AccountStatementPdf.LoadAsync(db, shop.Id, from, to, ct);
        var pdf = AccountStatementPdf.Build(shop, statement);
        return File(pdf, "application/pdf", $"SpazaSure-Statement-{shop.ShopCode ?? "account"}-{from:yyyyMMdd}-{to:yyyyMMdd}.pdf");
    }

    public static string? PeriodProblem(DateOnly from, DateOnly to)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));
        if (from == default || to == default) return "Choose the period for the statement.";
        if (from > to) return "The start date must be before the end date.";
        if (to > today.AddDays(1)) return "The statement can't end in the future.";
        if (to.DayNumber - from.DayNumber + 1 > AccountStatementPdf.MaxDays) return "A statement can cover at most two years.";
        return null;
    }
}
