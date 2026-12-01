using Pubwiz.Core.Discovery;
using Pubwiz.Core.Infrastructure.Platform;
using Pubwiz.Core.Profiles;

namespace Pubwiz.Tool.Wizard;

/// <summary>
/// What was picked in the wizard so far, so going back to the project list (e.g. to add another project) doesn't start
/// over: the same projects are selected, and each one's profile and order are the defaults.
/// </summary>
internal sealed class WizardMemory
{
    private static readonly StringComparer PathComparer = StringComparer.FromComparison(OperatingSystemInfo.PathComparison);

    private readonly HashSet<string> _selected = new(PathComparer);
    private readonly Dictionary<string, PublishProfile> _profiles = new(PathComparer);
    private readonly Dictionary<string, int> _orders = new(PathComparer);
    private string? _highlighted;

    /// <summary>Remembers the project list's answer.</summary>
    /// <param name="selected">The projects selected with Space; none when the highlighted one was chosen with Enter.</param>
    /// <param name="highlighted">The project under the cursor, or <c>null</c> for an action.</param>
    public void RememberProjects(IEnumerable<ProjectInfo> selected, ProjectInfo? highlighted)
    {
        _selected.Clear();
        _selected.UnionWith(selected.Select(p => p.FilePath));
        _highlighted = highlighted?.FilePath;
    }

    public bool WasSelected(ProjectInfo project) => _selected.Contains(project.FilePath);

    public bool WasHighlighted(ProjectInfo project) => _highlighted is not null && PathComparer.Equals(_highlighted, project.FilePath);

    public void RememberProfile(ProjectInfo project, PublishProfile profile) => _profiles[project.FilePath] = profile;

    /// <summary>The profile picked for the project before, or <c>null</c>.</summary>
    public PublishProfile? ProfileOf(ProjectInfo project) => _profiles.GetValueOrDefault(project.FilePath);

    public void RememberOrders(PublishBatch batch)
    {
        foreach (var (selection, step) in batch.Selections.Zip(batch.Steps))
        {
            _orders[selection.Project.FilePath] = step;
        }
    }

    /// <summary>The order chosen for the project before; 1 for a project that's new in the batch.</summary>
    public int OrderOf(ProjectInfo project) => _orders.GetValueOrDefault(project.FilePath, 1);
}
