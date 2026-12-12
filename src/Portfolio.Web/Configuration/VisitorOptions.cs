namespace Portfolio.Web.Configuration;

/// <summary>
/// All-time visitor counter settings
/// </summary>
public sealed class VisitorOptions
{
    public const string SectionName = "Visitors";

    /// <summary>Gets the writable directory holding visitors.json; empty keeps the count in memory only (development, tests).</summary>
    public string StatePath { get; init; } = string.Empty;

    /// <summary>Gets how long one visitor (browser or network address) counts once.</summary>
    public TimeSpan DedupeWindow { get; init; } = TimeSpan.FromHours(3);

    /// <summary>Gets how often a changed count is saved; batching keeps SD-card writes rare.</summary>
    public TimeSpan FlushInterval { get; init; } = TimeSpan.FromMinutes(1);
}
