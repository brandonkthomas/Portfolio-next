using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Portfolio.Web.Configuration;
using Portfolio.Web.Content.Projects;
using Portfolio.Web.Models;
using Portfolio.Web.Services;

namespace Portfolio.Web.Pages;

/// <summary>
/// Backs Projects page w/ validated catalog records + page-specific metadata
/// </summary>
/// <param name="options">Provides the public origin used for canonical URLs.</param>
/// <param name="projectCatalog">Provides validated project records for server-side rendering.</param>
public sealed class ProjectsModel(
    IOptions<PortfolioOptions> options,
    IProjectCatalog projectCatalog) : PortfolioPageModel(options)
{
    /// <summary>Gets the ordered projects rendered by the view.</summary>
    public IReadOnlyList<ProjectRecord> Projects { get; private set; } = [];

    /// <summary>Gets how many grid rows show before the rest collapse behind "Show more" (projects.css mirrors this per column count).</summary>
    public const int CollapsedRowCount = 4;

    /// <summary>Gets own-work projects rendered as grid cards w/ this request's actions.</summary>
    public IReadOnlyList<ProjectCard> OwnProjectCards { get; private set; } = [];

    /// <summary>Gets hosted applications rendered as a compact list.</summary>
    public CompactProjectSection HostedSection { get; private set; } = new("hosted-heading", "Hosted", []);

    /// <summary>Gets experiments rendered as a compact list.</summary>
    public CompactProjectSection ExperimentsSection { get; private set; } = new("experiments-heading", "Experiments", []);

    /// <summary>Gets the requesting client's platform, detected once per request.</summary>
    public ClientPlatform ClientPlatform { get; private set; }

    /// <summary>Returns a project's actions for this request (live site, platform downloads, then source), so the view never inspects the request.</summary>
    public IReadOnlyList<ProjectAction> GetActions(ProjectRecord project)
    {
        var actions = new List<ProjectAction>();

        if (project.LiveUrl is not null)
        {
            actions.Add(new ProjectAction("Visit", project.LiveUrl, $"Open {project.Title}"));
        }

        foreach (var download in project.Downloads.Where(download => download.IsAvailableOn(ClientPlatform)))
        {
            actions.Add(new ProjectAction(
                $"Download for {download.Label}",
                download.Url,
                $"Download {project.Title} for {download.Label}"));
        }

        if (project.SourceUrl is not null)
        {
            actions.Add(new ProjectAction("Source", project.SourceUrl, $"View {project.Title} on GitHub"));
        }

        return actions;
    }

    /// <summary>Filters the ordered catalog to one section, keeping catalog order.</summary>
    private ProjectRecord[] InSection(string section) =>
        Projects.Where(project => project.EffectiveSection == section).ToArray();

    /// <summary>Loads the project catalog and prepares metadata for server-side rendering.</summary>
    public void OnGet()
    {
        SetMetadata(new PageMetadata(
            NavigationKey: "projects",
            DocumentTitle: "Projects | brandonthomas.net",
            Description: "Projects | Brandon Thomas",
            CanonicalPath: "/projects"));
        Projects = projectCatalog.Projects;
        HostedSection = HostedSection with { Projects = InSection(ProjectSections.Hosted) };
        ExperimentsSection = ExperimentsSection with { Projects = InSection(ProjectSections.Experiments) };

        // The download list varies by platform. Portfolio HTML is never shared-cached, but Vary keeps any cache honest.
        ClientPlatform = ClientPlatformDetector.Detect(Request);
        Response.Headers.Append(HeaderNames.Vary, ClientPlatformDetector.VaryHeaders);
        OwnProjectCards = InSection(ProjectSections.Projects)
            .Select(project => new ProjectCard(project, GetActions(project)))
            .ToArray();
    }
}

/// <summary>
/// 1 compact Projects page section; rows after <see cref="VisibleCount"/> collapse behind "Show more"
/// </summary>
/// <param name="HeadingId">The heading element id the section is labelled by.</param>
/// <param name="Heading">The visible section heading.</param>
/// <param name="Projects">The section's entries in catalog order.</param>
public sealed record CompactProjectSection(string HeadingId, string Heading, IReadOnlyList<ProjectRecord> Projects)
{
    /// <summary>Gets how many rows show before the rest collapse.</summary>
    public const int VisibleCount = 5;

    /// <summary>Gets the rows shown by default.</summary>
    public IReadOnlyList<ProjectRecord> Visible => Projects.Take(VisibleCount).ToArray();

    /// <summary>Gets the rows inside the disclosure.</summary>
    public IReadOnlyList<ProjectRecord> Collapsed => Projects.Skip(VisibleCount).ToArray();
}

/// <summary>
/// 1 destination offered by a project card
/// </summary>
/// <param name="Label">The visible button text, such as "Download for iPhone".</param>
/// <param name="Url">The absolute URL or site-relative path.</param>
/// <param name="AccessibleName">The link's accessible name, naming the project.</param>
public sealed record ProjectAction(string Label, string Url, string AccessibleName)
{
    /// <summary>Gets whether the destination leaves this site.</summary>
    public bool IsExternal => !Url.StartsWith('/');
}

/// <summary>
/// 1 grid card: a single action links the whole card; several open a stacked action overlay
/// </summary>
/// <param name="Project">The catalog record.</param>
/// <param name="Actions">The actions available to this request, in display order.</param>
public sealed record ProjectCard(ProjectRecord Project, IReadOnlyList<ProjectAction> Actions);

/// <summary>
/// Shared card content: header (icon, title, arrow), clamped summary, and tags
/// </summary>
/// <param name="Project">The catalog record.</param>
/// <param name="TitleLink">The single action the title links to (stretched over the card), if any.</param>
/// <param name="Interactive">Whether the card opens something, which shows the corner arrow.</param>
public sealed record ProjectCardFace(ProjectRecord Project, ProjectAction? TitleLink, bool Interactive);
