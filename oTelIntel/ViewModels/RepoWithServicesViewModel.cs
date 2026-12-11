using oTelIntel.Models;

namespace oTelIntel.ViewModels;

public class RepoWithServicesViewModel
{
    public Repo Repo { get; set; } = null!;
    public IEnumerable<Service> Services { get; set; } = [];
}
