using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>Clusters including their kubeconfig. This is what controllers and services use.</summary>
public interface IClusterRepository
{
    Cluster? GetById(int id);
    int Insert(Cluster cluster);

    /// <summary>
    /// Updates a cluster. When <paramref name="updateKubeConfig"/> is <c>false</c> the stored
    /// kubeconfig is left untouched.
    /// </summary>
    void Update(Cluster cluster, bool updateKubeConfig = true);

    IEnumerable<Cluster> GetAll();
    void Delete(int id);
}
