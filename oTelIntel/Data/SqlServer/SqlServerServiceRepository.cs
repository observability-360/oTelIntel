using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerServiceRepository(string connectionString) : IServiceRepository
{
    public IEnumerable<Service> GetByRepoId(int repoId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Service>(
            """
            SELECT Id, RepoId, Name, Path, Language,
                   OtelServiceName, HasTraces, HasMetrics, HasLogs, Include
            FROM dbo.Services WHERE RepoId = @RepoId ORDER BY Name
            """,
            new { RepoId = repoId });
    }

    public void Insert(Service service)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO dbo.Services (RepoId, Name, Path, Language, OtelServiceName, HasTraces, HasMetrics, HasLogs, Include)
            VALUES (@RepoId, @Name, @Path, @Language, @OtelServiceName, @HasTraces, @HasMetrics, @HasLogs, @Include)
            """,
            new { service.RepoId, service.Name, service.Path, service.Language,
                  service.OtelServiceName, service.HasTraces, service.HasMetrics, service.HasLogs, service.Include });
    }

    public void SetInclude(int id, bool include)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute("UPDATE dbo.Services SET Include = @Include WHERE Id = @Id", new { Id = id, Include = include });
    }

    public IEnumerable<Service> GetByApplicationId(int applicationId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Service>(
            """
            SELECT s.Id, s.RepoId, s.Name, s.Path, s.Language,
                   s.OtelServiceName, s.HasTraces, s.HasMetrics, s.HasLogs, s.Include
            FROM   dbo.Services s
            JOIN   dbo.ApplicationRepos ar ON ar.RepoId = s.RepoId
            WHERE  ar.ApplicationId = @ApplicationId
            ORDER BY s.Name
            """,
            new { ApplicationId = applicationId });
    }

    public void DeleteByRepoId(int repoId)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute("DELETE FROM dbo.Services WHERE RepoId = @RepoId", new { RepoId = repoId });
    }
}
