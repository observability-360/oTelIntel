using oTelIntel.Models;

namespace oTelIntel.Data;

public interface IApplicationClusterRepository
{
    IEnumerable<Cluster> GetClustersByApplicationId(int applicationId);
    bool IsLinked(int applicationId, int clusterId);
    void Link(int applicationId, int clusterId);
    void Unlink(int applicationId, int clusterId);
}
