using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

public class SqliteClusterMetadataRepository(string connectionString) : IClusterMetadataRepository
{
    // LastVerifiedAt is derived: the most recent run against this cluster for any application.
    // It is read from the joined row's real VerifiedAt column rather than computed with MAX():
    // an expression has no declared type, so Dapper receives a plain string and cannot map it
    // to DateTime?.
    private const string SelectFromClusters =
        """
        SELECT c.Id, c.Name, c.UseInClusterConfig, c.Namespace, c.CollectorServiceName,
               c.CountConnectorPort, c.CountConnectorScrapeAttempts, c.CountConnectorScrapeDelaySeconds,
               lv.VerifiedAt AS LastVerifiedAt
        FROM   Clusters c
        LEFT JOIN Verifications lv
               ON lv.Id = (SELECT v.Id FROM Verifications v WHERE v.ClusterId = c.Id
                           ORDER BY v.VerifiedAt DESC, v.Id DESC LIMIT 1)
        """;

    public Cluster? GetById(int id)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.QuerySingleOrDefault<Cluster>(
            $"{SelectFromClusters} WHERE c.Id = @Id",
            new { Id = id });
    }

    public int Insert(Cluster cluster)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.QuerySingle<int>(
            """
            INSERT INTO Clusters (Name, UseInClusterConfig, Namespace, CollectorServiceName, CountConnectorPort, CountConnectorScrapeAttempts, CountConnectorScrapeDelaySeconds)
            VALUES (@Name, @UseInClusterConfig, @Namespace, @CollectorServiceName, @CountConnectorPort, @CountConnectorScrapeAttempts, @CountConnectorScrapeDelaySeconds);
            SELECT last_insert_rowid();
            """,
            new { cluster.Name, cluster.UseInClusterConfig, cluster.Namespace, cluster.CollectorServiceName, cluster.CountConnectorPort, cluster.CountConnectorScrapeAttempts, cluster.CountConnectorScrapeDelaySeconds });
    }

    public void Update(Cluster cluster)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            """
            UPDATE Clusters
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
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Cluster>($"{SelectFromClusters} ORDER BY c.Name COLLATE NOCASE").ToList();
    }

    public void Delete(int id)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute("DELETE FROM Clusters WHERE Id = @Id", new { Id = id });
    }
}
