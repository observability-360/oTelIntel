using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>
/// Cluster rows without credentials. Implemented per storage provider. <see cref="Cluster.KubeConfigContent"/>
/// is never read or written here: <see cref="ClusterRepository"/> adds it from <see cref="IClusterSecretRepository"/>.
/// </summary>
public interface IClusterMetadataRepository
{
    Cluster? GetById(int id);
    int Insert(Cluster cluster);
    void Update(Cluster cluster);
    IEnumerable<Cluster> GetAll();
    void Delete(int id);
}
