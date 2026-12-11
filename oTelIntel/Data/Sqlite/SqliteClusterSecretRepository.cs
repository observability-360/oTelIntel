using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Security;

namespace oTelIntel.Data.Sqlite;

public class SqliteClusterSecretRepository(string connectionString, ISecretProtector secretProtector) : IClusterSecretRepository
{
    public string? Get(int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        var stored = connection.QuerySingleOrDefault<string?>(
            "SELECT KubeConfigContent FROM ClusterSecrets WHERE ClusterId = @ClusterId",
            new { ClusterId = clusterId });
        return secretProtector.Unprotect(stored);
    }

    public IReadOnlyDictionary<int, string> GetAll()
    {
        using var connection = new SqliteConnection(connectionString);
        return connection
            .Query<(int ClusterId, string Content)>("SELECT ClusterId, KubeConfigContent FROM ClusterSecrets")
            .ToDictionary(r => r.ClusterId, r => secretProtector.Unprotect(r.Content)!);
    }

    public void Set(int clusterId, string? kubeConfig)
    {
        var protectedValue = secretProtector.Protect(kubeConfig);
        if (protectedValue is null)
        {
            Delete(clusterId);
            return;
        }

        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO ClusterSecrets (ClusterId, KubeConfigContent) VALUES (@ClusterId, @Content)
            ON CONFLICT(ClusterId) DO UPDATE SET KubeConfigContent = excluded.KubeConfigContent
            """,
            new { ClusterId = clusterId, Content = protectedValue });
    }

    public void Delete(int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute("DELETE FROM ClusterSecrets WHERE ClusterId = @ClusterId", new { ClusterId = clusterId });
    }

    public int DeleteOrphans(IReadOnlyCollection<int> existingClusterIds)
    {
        // The ids come from whichever store holds the clusters, possibly another database, so the
        // comparison happens here rather than as a join.
        var existing = existingClusterIds.ToHashSet();

        using var connection = new SqliteConnection(connectionString);
        var orphans = connection.Query<int>("SELECT ClusterId FROM ClusterSecrets")
            .Where(id => !existing.Contains(id))
            .ToList();

        if (orphans.Count > 0)
            connection.Execute("DELETE FROM ClusterSecrets WHERE ClusterId IN @Ids", new { Ids = orphans });
        return orphans.Count;
    }

    /// <summary>
    /// Encrypts rows still holding plaintext, written before encryption was introduced and carried
    /// over by the move from the Clusters table. Idempotent: rows already ciphertext are skipped.
    /// </summary>
    public int EncryptLegacyPlaintext()
    {
        using var connection = new SqliteConnection(connectionString);
        var rows = connection.Query<(int ClusterId, string Content)>(
            "SELECT ClusterId, KubeConfigContent FROM ClusterSecrets");

        var encryptedCount = 0;
        foreach (var (clusterId, content) in rows)
        {
            if (string.IsNullOrEmpty(content) || secretProtector.IsProtected(content))
                continue;

            connection.Execute(
                "UPDATE ClusterSecrets SET KubeConfigContent = @Content WHERE ClusterId = @ClusterId",
                new { Content = secretProtector.Protect(content), ClusterId = clusterId });
            encryptedCount++;
        }
        return encryptedCount;
    }
}
