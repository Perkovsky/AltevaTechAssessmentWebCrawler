namespace Crawler.Domain.Jobs;

/// <summary>How pages of a job are fetched. Persisted as its name, so never rename members.</summary>
public enum RenderMode
{
    /// <summary>Plain HTTP first; pages that look client-side rendered are re-crawled in a headless browser.</summary>
    Auto,

    /// <summary>Every page is rendered in a headless browser.</summary>
    Always,

    /// <summary>Plain HTTP only; links built by JavaScript are not discovered.</summary>
    Never,
}
