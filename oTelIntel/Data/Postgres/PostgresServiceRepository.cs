using Dapper;
using Npgsql;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresServiceRepository(string connectionString) : IServiceRepository
{
    private const string Columns =
        """
        s.id, s.repo_id AS RepoId, s.name, s.path, s.language,
        s.otel_service_name AS OtelServiceName, s.has_traces AS HasTraces, s.has_metrics AS HasMetrics,
        s.has_logs AS HasLogs, s.include
        """;

    public IEnumerable<Service> GetByRepoId(int repoId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Service>(
            $"SELECT {Columns} FROM services s WHERE s.repo_id = @RepoId ORDER BY lower(s.name)",
            new { RepoId = repoId });
    }

    public void Insert(Service service)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO services (repo_id, name, path, language, otel_service_name, has_traces, has_metrics, has_logs, include)
            VALUES (@RepoId, @Name, @Path, @Language, @OtelServiceName, @HasTraces, @HasMetrics, @HasLogs, @Include)
            """,
            new { service.RepoId, service.Name, service.Path, service.Language,
                  service.OtelServiceName, service.HasTraces, service.HasMetrics, service.HasLogs, service.Include });
    }

    public void SetInclude(int id, bool include)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute("UPDATE services SET include = @Include WHERE id = @Id", new { Id = id, Include = include });
    }

    public IEnumerable<Service> GetByApplicationId(int applicationId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Service>(
            $"""
            SELECT {Columns}
            FROM   services s
            JOIN   application_repos ar ON ar.repo_id = s.repo_id
            WHERE  ar.application_id = @ApplicationId
            ORDER BY lower(s.name)
            """,
            new { ApplicationId = applicationId });
    }

    public void DeleteByRepoId(int repoId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute("DELETE FROM services WHERE repo_id = @RepoId", new { RepoId = repoId });
    }
}
