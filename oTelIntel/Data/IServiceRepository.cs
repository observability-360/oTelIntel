using oTelIntel.Models;

namespace oTelIntel.Data;

public interface IServiceRepository
{
    IEnumerable<Service> GetByRepoId(int repoId);
    void Insert(Service service);
    void SetInclude(int id, bool include);
    IEnumerable<Service> GetByApplicationId(int applicationId);
    void DeleteByRepoId(int repoId);
}
