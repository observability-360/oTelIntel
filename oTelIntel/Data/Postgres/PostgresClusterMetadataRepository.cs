using Dapper;
using Npgsql;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresClusterMetadataRepository(string connectionString) : IClusterMetadataRepository
{
    // LastVerifiedAt is derived: the most recent run against this cluster for any application.
    private const string SelectFromClusters =
        """
        SELECT c.id, c.name, c.use_in_cluster_config AS UseInClusterConfig, c.namespace,
               c.collector_service_name AS CollectorServiceName,
               c.count_connector_port AS CountConnectorPort,
               c.count_connector_scrape_attempts AS CountConnectorScrapeAttempts,
               c.count_connector_scrape_delay_seconds AS CountConnectorScrapeDelaySeconds,
               lv.verified_at AS LastVerifiedAt
        FROM   clusters c
        LEFT JOIN LATERAL (SELECT v.verified_at FROM verifications v
                           WHERE v.cluster_id = c.id
                           ORDER BY v.verified_at DESC, v.id DESC
                           LIMIT 1) lv ON true
        """;

    public Cluster? GetById(int id)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.QuerySingleOrDefault<Cluster>(
            $"{SelectFromClusters} WHERE c.id = @Id",
            new { Id = id });
    }

    public int Insert(Cluster cluster)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.QuerySingle<int>(
            """
            INSERT INTO clusters (name, use_in_cluster_config, namespace, collector_service_name, count_connector_port,
                                  count_connector_scrape_attempts, count_connector_scrape_delay_seconds)
            VALUES (@Name, @UseInClusterConfig, @Namespace, @CollectorServiceName, @CountConnectorPort,
                    @CountConnectorScrapeAttempts, @CountConnectorScrapeDelaySeconds)
            RETURNING id
            """,
            new { cluster.Name, cluster.UseInClusterConfig, cluster.Namespace, cluster.CollectorServiceName, cluster.CountConnectorPort, cluster.CountConnectorScrapeAttempts, cluster.CountConnectorScrapeDelaySeconds });
    }

    public void Update(Cluster cluster)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            """
            UPDATE clusters
               SET name = @Name, use_in_cluster_config = @UseInClusterConfig,
                   namespace = @Namespace,
                   collector_service_name = @CollectorServiceName,
                   count_connector_port = @CountConnectorPort,
                   count_connector_scrape_attempts = @CountConnectorScrapeAttempts,
                   count_connector_scrape_delay_seconds = @CountConnectorScrapeDelaySeconds
             WHERE id = @Id
            """,
            new { cluster.Name, cluster.UseInClusterConfig, cluster.Namespace, cluster.CollectorServiceName, cluster.CountConnectorPort, cluster.CountConnectorScrapeAttempts, cluster.CountConnectorScrapeDelaySeconds, cluster.Id });
    }

    public IEnumerable<Cluster> GetAll()
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Cluster>($"{SelectFromClusters} ORDER BY lower(c.name)").ToList();
    }

    public void Delete(int id)
    {
        // Links and verification runs go with it through ON DELETE CASCADE.
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute("DELETE FROM clusters WHERE id = @Id", new { Id = id });
    }
}
