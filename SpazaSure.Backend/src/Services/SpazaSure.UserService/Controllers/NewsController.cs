using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Models;

namespace SpazaSure.UserService.Controllers;

public record NewsLinkDto(string Label, string Url);

internal static class NewsShape
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static List<NewsLinkDto> Links(string? json)
    {
        try { return JsonSerializer.Deserialize<List<NewsLinkDto>>(json ?? "[]", Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string LinksJson(IEnumerable<NewsLinkDto> links) => JsonSerializer.Serialize(links, Json);

    public static object Public(NewsArticle n) => new
    {
        n.Id, n.Category, Date = n.PublishedOn.ToString("yyyy-MM-dd"), n.Title, n.Summary, n.Body, n.Source,
        Links = Links(n.LinksJson),
    };

    public static object Admin(NewsArticle n) => new
    {
        n.Id, n.Category, Date = n.PublishedOn.ToString("yyyy-MM-dd"), n.Title, n.Summary, n.Body, n.Source,
        Links = Links(n.LinksJson), n.IsPublished, n.CreatedAt, n.UpdatedAt,
    };
}

/// <summary>The News tab's stories, newest first. Anyone can read them (also before signing in).</summary>
[ApiController]
[Route("api/public/news")]
[AllowAnonymous]
public class NewsController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await db.NewsArticles.AsNoTracking()
            .Where(n => n.IsPublished)
            .OrderByDescending(n => n.PublishedOn).ThenByDescending(n => n.CreatedAt)
            .Take(200)
            .ToListAsync(ct);
        // Phones may keep the list for a few minutes
        Response.Headers.CacheControl = "public, max-age=120";
        return Ok(ApiResponse<object>.Ok(new { Items = items.Select(NewsShape.Public) }));
    }
}

/// <summary>Admins add, edit, hide and delete News stories. Changes reach the app on its next refresh.</summary>
[ApiController]
[Route("api/admin/news")]
[Authorize(Roles = "admin")]
public class AdminNewsController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await db.NewsArticles.AsNoTracking()
            .OrderByDescending(n => n.PublishedOn).ThenByDescending(n => n.CreatedAt)
            .ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(items.Select(NewsShape.Admin)));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] NewsArticleRequest req, CancellationToken ct)
    {
        var article = new NewsArticle();
        if (Apply(article, req) is { } problem) return BadRequest(ApiResponse.Fail(problem));
        db.NewsArticles.Add(article);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(NewsShape.Admin(article),
            article.IsPublished ? "Story published. It shows in the app on the next refresh." : "Story saved as hidden."));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] NewsArticleRequest req, CancellationToken ct)
    {
        var article = await db.NewsArticles.FindAsync([id], ct);
        if (article is null) return NotFound(ApiResponse.Fail("Story not found."));
        if (Apply(article, req) is { } problem) return BadRequest(ApiResponse.Fail(problem));
        article.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(NewsShape.Admin(article), "Story saved."));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var removed = await db.NewsArticles.Where(n => n.Id == id).ExecuteDeleteAsync(ct);
        return removed == 0 ? NotFound(ApiResponse.Fail("Story not found.")) : Ok(ApiResponse.Ok("Story deleted."));
    }

    /// <summary>Checks the request and copies it onto the story; returns what is wrong, or null.</summary>
    internal static string? Apply(NewsArticle a, NewsArticleRequest req)
    {
        var title = req.Title?.Trim() ?? "";
        var summary = req.Summary?.Trim() ?? "";
        var category = req.Category?.Trim() ?? "";
        var source = req.Source?.Trim() ?? "";
        if (title.Length is < 5 or > 300) return "Give the story a title (5 to 300 characters).";
        if (summary.Length is < 10 or > 4000) return "Write a short summary (10 to 4,000 characters).";
        if (category.Length is < 2 or > 80) return "Choose a category, e.g. Fact-check or Policy update.";
        if (source.Length is < 2 or > 300) return "Say who published it, e.g. SABC News.";
        if (req.Body is { Length: > 20000 }) return "The full text can be at most 20,000 characters.";
        if (req.Date is not { } date || date > DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2)).AddDays(1))
            return "Enter the date it was published (not in the future).";

        var links = new List<NewsLinkDto>();
        foreach (var l in req.Links ?? [])
        {
            var label = l.Label?.Trim() ?? "";
            var url = l.Url?.Trim() ?? "";
            if (label.Length == 0 && url.Length == 0) continue;
            if (label.Length is < 2 or > 100) return "Each link needs a short label, e.g. Read the article.";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return $"\"{label}\" needs a full https:// link.";
            links.Add(new NewsLinkDto(label, uri.ToString()));
        }
        if (links.Count > 10) return "A story can have at most 10 links.";

        a.Title = title;
        a.Summary = summary;
        a.Category = category;
        a.Source = source;
        a.Body = string.IsNullOrWhiteSpace(req.Body) ? null : req.Body.Trim();
        a.PublishedOn = date;
        a.LinksJson = NewsShape.LinksJson(links);
        a.IsPublished = req.IsPublished ?? true;
        return null;
    }
}

public record NewsLinkRequest(string? Label, string? Url);

public record NewsArticleRequest(
    string? Category, DateOnly? Date, string? Title, string? Summary, string? Source,
    string? Body = null, List<NewsLinkRequest>? Links = null, bool? IsPublished = null);
