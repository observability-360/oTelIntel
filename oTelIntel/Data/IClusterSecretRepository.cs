namespace oTelIntel.Data;

/// <summary>
/// Kubeconfig content per cluster, encrypted at rest. Always local SQLite, whichever store holds
/// the rest of the data, so there is no SQL Server implementation.
/// </summary>
public interface IClusterSecretRepository
{
    /// <summary>The decrypted kubeconfig, or null when the cluster has none.</summary>
    string? Get(int clusterId);

    /// <summary>Decrypted kubeconfigs keyed by cluster id.</summary>
    IReadOnlyDictionary<int, string> GetAll();

    /// <summary>Encrypts and stores <paramref name="kubeConfig"/>. Null or empty removes the secret.</summary>
    void Set(int clusterId, string? kubeConfig);

    void Delete(int clusterId);

    /// <summary>
    /// Removes secrets whose cluster is not in <paramref name="existingClusterIds"/>, so credentials
    /// for deleted clusters do not linger. Returns the number removed.
    /// </summary>
    int DeleteOrphans(IReadOnlyCollection<int> existingClusterIds);

    /// <summary>Encrypts secrets still stored as legacy plaintext. Returns the number changed.</summary>
    int EncryptLegacyPlaintext();
}
