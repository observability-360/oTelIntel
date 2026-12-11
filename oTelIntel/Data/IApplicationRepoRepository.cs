using oTelIntel.Models;

namespace oTelIntel.Data;

public interface IApplicationRepoRepository
{
    IEnumerable<Repo> GetReposByApplicationId(int applicationId);
    IEnumerable<Application> GetApplicationsForRepo(int repoId);
    void Link(int applicationId, int repoId);
    void Unlink(int applicationId, int repoId);
}
