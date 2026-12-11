using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerApplicationClusterRepository(string connectionString) : IApplicationClusterRepository
{
    public IEnumerable<Cluster> GetClustersByApplicationId(int applicationId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Cluster>(
            """
            SELECT c.Id, c.Name, c.Namespace, c.CollectorServiceName,
                   c.CountConnectorPort, c.CountConnectorScrapeAttempts,
                   c.CountConnectorScrapeDelaySeconds,
                   lv.VerifiedAt AS LastVerifiedAt
            FROM   dbo.Clusters c
            JOIN   dbo.ApplicationClusters ac ON ac.ClusterId = c.Id
            -- Latest run for this application/cluster pair only.
            OUTER APPLY (SELECT TOP (1) v.VerifiedAt FROM dbo.Verifications v
                         WHERE  v.ClusterId = c.Id AND v.ApplicationId = ac.ApplicationId
                         ORDER BY v.VerifiedAt DESC, v.Id DESC) lv
            WHERE  ac.ApplicationId = @ApplicationId
            ORDER BY c.Name
            """,
            new { ApplicationId = applicationId })
            .Select(c => { c.LastVerifiedAt = SqlServerDates.AsUtc(c.LastVerifiedAt); return c; })
            .ToList();
    }

    public bool IsLinked(int applicationId, int clusterId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.ExecuteScalar<bool>(
            """
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ApplicationClusters
                                          WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId)
                             THEN 1 ELSE 0 END AS bit)
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public void Link(int applicationId, int clusterId)
    {
        // Equivalent of SQLite's INSERT OR IGNORE: linking twice is a no-op.
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO dbo.ApplicationClusters (ApplicationId, ClusterId)
            SELECT @ApplicationId, @ClusterId
            WHERE NOT EXISTS (SELECT 1 FROM dbo.ApplicationClusters
                              WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId)
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public void Unlink(int applicationId, int clusterId)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            "DELETE FROM dbo.ApplicationClusters WHERE ApplicationId = @ApplicationId AND ClusterId = @ClusterId",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }
}
