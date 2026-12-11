using oTelIntel.Models;

namespace oTelIntel.Data;

/// <summary>
/// Combines cluster metadata (SQLite or SQL Server) with its kubeconfig (always local SQLite).
/// The two stores cannot share a transaction, so each write is ordered to make a partial failure
/// recoverable: an insert that fails half-way leaves a cluster without a kubeconfig (re-enter it),
/// and a secret left behind by a failed delete is removed at startup.
/// </summary>
public class ClusterRepository(IClusterMetadataRepository metadata, IClusterSecretRepository secrets) : IClusterRepository
{
    public Cluster? GetById(int id)
    {
        var cluster = metadata.GetById(id);
        if (cluster is not null)
            cluster.KubeConfigContent = secrets.Get(id);
        return cluster;
    }

    public int Insert(Cluster cluster)
    {
        var id = metadata.Insert(cluster);
        secrets.Set(id, cluster.KubeConfigContent);
        return id;
    }

    public void Update(Cluster cluster, bool updateKubeConfig = true)
    {
        metadata.Update(cluster);
        if (updateKubeConfig)
            secrets.Set(cluster.Id, cluster.KubeConfigContent);
    }

    public IEnumerable<Cluster> GetAll()
    {
        var kubeConfigs = secrets.GetAll();
        var clusters = metadata.GetAll().ToList();
        foreach (var cluster in clusters)
            cluster.KubeConfigContent = kubeConfigs.GetValueOrDefault(cluster.Id);
        return clusters;
    }

    public void Delete(int id)
    {
        // Metadata first: if the secret delete then fails, the orphan is cleaned up at startup.
        metadata.Delete(id);
        secrets.Delete(id);
    }
}
