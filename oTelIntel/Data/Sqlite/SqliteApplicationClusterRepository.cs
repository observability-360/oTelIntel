using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

public class SqliteApplicationClusterRepository(string connectionString) : IApplicationClusterRepository
{
    public IEnumerable<Cluster> GetClustersByApplicationId(int applicationId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Cluster>(
            """
            SELECT c.Id, c.Name, c.Namespace, c.CollectorServiceName,
                   c.CountConnectorPort, c.CountConnectorScrapeAttempts,
                   c.CountConnectorScrapeDelaySeconds,
                   lv.VerifiedAt AS LastVerifiedAt
            FROM   Clusters c
            JOIN   ApplicationClusters ac ON ac.ClusterId = c.Id
            -- Latest run for this pair, joined so VerifiedAt keeps its declared type for Dapper.
            LEFT JOIN Verifications lv
                   ON lv.Id = (SELECT v.Id FROM Verifications v
                               WHERE  v.ClusterId = c.Id AND v.ApplicationId = ac.ApplicationId
                               ORDER BY v.VerifiedAt DESC, v.Id DESC LIMIT 1)
            WHERE  ac.ApplicationId = @ApplicationId
            ORDER BY c.Name COLLATE NOCASE
            """,
            new { ApplicationId = applicationId });
    }

    public bool IsLinked(int applicationId, int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.ExecuteScalar<bool>(
            "SELECT EXISTS (SELECT 1 FROM ApplicationClusters WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId)",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public void Link(int applicationId, int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "INSERT OR IGNORE INTO ApplicationClusters (ApplicationId, ClusterId) VALUES (@ApplicationId, @ClusterId)",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public void Unlink(int applicationId, int clusterId)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "DELETE FROM ApplicationClusters WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }
}
