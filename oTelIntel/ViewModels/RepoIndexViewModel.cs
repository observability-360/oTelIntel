using oTelIntel.Models;

namespace oTelIntel.ViewModels;

public class RepoIndexViewModel
{
    public IReadOnlyList<RepoWithApplicationsRow> Rows { get; init; } = [];
    public int? FilterApplicationId { get; init; }
    public string? FilterApplicationName { get; init; }
}

public record RepoWithApplicationsRow(Repo Repo, IReadOnlyList<Application> Applications);
