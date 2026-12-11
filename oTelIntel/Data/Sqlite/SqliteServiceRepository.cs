using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

public class SqliteServiceRepository(string connectionString) : IServiceRepository
{
    public IEnumerable<Service> GetByRepoId(int repoId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Service>(
            """
            SELECT Id, RepoId, Name, Path, Language,
                   OtelServiceName, HasTraces, HasMetrics, HasLogs, Include
            FROM Services WHERE RepoId = @RepoId ORDER BY Name COLLATE NOCASE
            """,
            new { RepoId = repoId });
    }

    public void Insert(Service service)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO Services (RepoId, Name, Path, Language, OtelServiceName, HasTraces, HasMetrics, HasLogs, Include)
            VALUES (@RepoId, @Name, @Path, @Language, @OtelServiceName, @HasTraces, @HasMetrics, @HasLogs, @Include)
            """,
            new { service.RepoId, service.Name, service.Path, service.Language,
                  service.OtelServiceName, service.HasTraces, service.HasMetrics, service.HasLogs, service.Include });
    }

    public void SetInclude(int id, bool include)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute("UPDATE Services SET Include = @Include WHERE Id = @Id", new { Id = id, Include = include });
    }

    public IEnumerable<Service> GetByApplicationId(int applicationId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Service>(
            """
            SELECT s.Id, s.RepoId, s.Name, s.Path, s.Language,
                   s.OtelServiceName, s.HasTraces, s.HasMetrics, s.HasLogs, s.Include
            FROM   Services s
            JOIN   Repos r             ON r.Id  = s.RepoId
            JOIN   ApplicationRepos ar ON ar.RepoId = r.Id
            WHERE  ar.ApplicationId = @ApplicationId
            ORDER BY s.Name COLLATE NOCASE
            """,
            new { ApplicationId = applicationId });
    }

    public void DeleteByRepoId(int repoId)
    {
        try
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Execute("DELETE FROM Services WHERE RepoId = @RepoId", new { RepoId = repoId });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error deleting services for RepoId {repoId}: {ex.Message}");
            throw;
        }

    }
}
