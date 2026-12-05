using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using SpazaSure.Infrastructure.Data;
using SpazaSure.ProductService.Services;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;

namespace SpazaSure.ProductService.Controllers;

public sealed record KwaziRequest(List<KwaziTurn>? Messages);

/// <summary>
/// Kwazi's answers to typed questions. Each answer is a paid Claude call, so each account gets
/// a daily allowance. When Claude isn't available the reply is source "unavailable" and the app
/// answers from its built-in list instead.
/// </summary>
[ApiController]
[Route("api/customer/verify/kwazi")]
[Authorize]
public class KwaziController(
    KwaziService kwazi, IMemoryCache cache, SpazaSureDbContext db, EventPublisher events) : ControllerBase
{
    public const int MaxQuestionsPerDay = 60;

    [HttpPost]
    public async Task<IActionResult> Ask([FromBody] KwaziRequest req, CancellationToken ct)
    {
        var messages = req.Messages ?? [];
        if (KwaziService.Transcript(messages) is null)
            return BadRequest(ApiResponse.Fail("Type a question for Kwazi."));

        var key = $"kwazi:{User.FindFirstValue(ClaimTypes.NameIdentifier)}:{DateTime.UtcNow:yyyyMMdd}";
        var used = cache.Get<int>(key);
        if (used >= MaxQuestionsPerDay)
            return Ok(ApiResponse<object>.Ok(new { source = "unavailable", reason = "daily_limit" }));

        var (reply, unavailable) = await kwazi.AskAsync(messages, ct);
        if (reply is null)
        {
            if (unavailable is ClaudeHealth.OutOfCredit or ClaudeHealth.BadKey)
                await ClaudeHealth.AlertAdminsIfDueAsync(db, events, ct);
            return Ok(ApiResponse<object>.Ok(new { source = "unavailable", reason = unavailable }));
        }

        cache.Set(key, used + 1, TimeSpan.FromDays(1));
        return Ok(ApiResponse<object>.Ok(new
        {
            source = "claude",
            reply = reply.Reply.Trim(),
            offerReport = reply.OfferReport,
            offerScan = reply.OfferScan,
        }));
    }
}
