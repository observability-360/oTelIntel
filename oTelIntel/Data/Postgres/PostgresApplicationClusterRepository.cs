using Dapper;
using Npgsql;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresApplicationClusterRepository(string connectionString) : IApplicationClusterRepository
{
    public IEnumerable<Cluster> GetClustersByApplicationId(int applicationId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Cluster>(
            """
            SELECT c.id, c.name, c.namespace, c.collector_service_name AS CollectorServiceName,
                   c.count_connector_port AS CountConnectorPort,
                   c.count_connector_scrape_attempts AS CountConnectorScrapeAttempts,
                   c.count_connector_scrape_delay_seconds AS CountConnectorScrapeDelaySeconds,
                   lv.verified_at AS LastVerifiedAt
            FROM   clusters c
            JOIN   application_clusters ac ON ac.cluster_id = c.id
            -- Latest run for this application/cluster pair only.
            LEFT JOIN LATERAL (SELECT v.verified_at FROM verifications v
                               WHERE  v.cluster_id = c.id AND v.application_id = ac.application_id
                               ORDER BY v.verified_at DESC, v.id DESC
                               LIMIT 1) lv ON true
            WHERE  ac.application_id = @ApplicationId
            ORDER BY lower(c.name)
            """,
            new { ApplicationId = applicationId })
            .ToList();
    }

    public bool IsLinked(int applicationId, int clusterId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.ExecuteScalar<bool>(
            """
            SELECT EXISTS (SELECT 1 FROM application_clusters
                           WHERE application_id = @ApplicationId AND cluster_id = @ClusterId)
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public void Link(int applicationId, int clusterId)
    {
        // Equivalent of SQLite's INSERT OR IGNORE: linking twice is a no-op.
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO application_clusters (application_id, cluster_id) VALUES (@ApplicationId, @ClusterId)
            ON CONFLICT DO NOTHING
            """,
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }

    public void Unlink(int applicationId, int clusterId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            "DELETE FROM application_clusters WHERE application_id = @ApplicationId AND cluster_id = @ClusterId",
            new { ApplicationId = applicationId, ClusterId = clusterId });
    }
}
