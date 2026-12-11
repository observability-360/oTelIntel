using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerClusterMetadataRepository(string connectionString) : IClusterMetadataRepository
{
    // LastVerifiedAt is derived: the most recent run against this cluster for any application.
    private const string SelectFromClusters =
        """
        SELECT c.Id, c.Name, c.UseInClusterConfig, c.Namespace, c.CollectorServiceName,
               c.CountConnectorPort, c.CountConnectorScrapeAttempts, c.CountConnectorScrapeDelaySeconds,
               lv.VerifiedAt AS LastVerifiedAt
        FROM   dbo.Clusters c
        OUTER APPLY (SELECT TOP (1) v.VerifiedAt FROM dbo.Verifications v
                     WHERE v.ClusterId = c.Id
                     ORDER BY v.VerifiedAt DESC, v.Id DESC) lv
        """;

    public Cluster? GetById(int id)
    {
        using var connection = new SqlConnection(connectionString);
        return WithUtc(connection.QuerySingleOrDefault<Cluster>(
            $"{SelectFromClusters} WHERE c.Id = @Id",
            new { Id = id }));
    }

    public int Insert(Cluster cluster)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.QuerySingle<int>(
            """
            INSERT INTO dbo.Clusters (Name, UseInClusterConfig, Namespace, CollectorServiceName, CountConnectorPort, CountConnectorScrapeAttempts, CountConnectorScrapeDelaySeconds)
            OUTPUT INSERTED.Id
            VALUES (@Name, @UseInClusterConfig, @Namespace, @CollectorServiceName, @CountConnectorPort, @CountConnectorScrapeAttempts, @CountConnectorScrapeDelaySeconds)
            """,
            new { cluster.Name, cluster.UseInClusterConfig, cluster.Namespace, cluster.CollectorServiceName, cluster.CountConnectorPort, cluster.CountConnectorScrapeAttempts, cluster.CountConnectorScrapeDelaySeconds });
    }

    public void Update(Cluster cluster)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            """
            UPDATE dbo.Clusters
               SET Name = @Name, UseInClusterConfig = @UseInClusterConfig,
                   Namespace = @Namespace,
                   CollectorServiceName = @CollectorServiceName,
                   CountConnectorPort = @CountConnectorPort,
                   CountConnectorScrapeAttempts = @CountConnectorScrapeAttempts,
                   CountConnectorScrapeDelaySeconds = @CountConnectorScrapeDelaySeconds
             WHERE Id = @Id
            """,
            new { cluster.Name, cluster.UseInClusterConfig, cluster.Namespace, cluster.CollectorServiceName, cluster.CountConnectorPort, cluster.CountConnectorScrapeAttempts, cluster.CountConnectorScrapeDelaySeconds, cluster.Id });
    }

    public IEnumerable<Cluster> GetAll()
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Cluster>($"{SelectFromClusters} ORDER BY c.Name").Select(WithUtc).ToList()!;
    }

    public void Delete(int id)
    {
        // Links and verification runs go with it through ON DELETE CASCADE.
        using var connection = new SqlConnection(connectionString);
        connection.Execute("DELETE FROM dbo.Clusters WHERE Id = @Id", new { Id = id });
    }

    private static Cluster? WithUtc(Cluster? cluster)
    {
        if (cluster is not null)
            cluster.LastVerifiedAt = SqlServerDates.AsUtc(cluster.LastVerifiedAt);
        return cluster;
    }
}
