using SpazaSure.Shared.Models;

namespace SpazaSure.Infrastructure.Entities;

/// <summary>
/// A story in the app's News tab: South African coverage on illicit trade, counterfeit goods and
/// food safety, curated by SpazaSure admins. Links (JSON list of label and url) point to where it
/// was published: an article, a PDF or a video.
/// </summary>
public class NewsArticle : BaseEntity
{
    public string Category { get; set; } = "";
    public DateOnly PublishedOn { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    /// <summary>Optional longer text shown on the story's own page.</summary>
    public string? Body { get; set; }
    public string Source { get; set; } = "";
    public string LinksJson { get; set; } = "[]";
    public bool IsPublished { get; set; } = true;
}
