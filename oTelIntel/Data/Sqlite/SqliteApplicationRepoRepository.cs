using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

public class SqliteApplicationRepoRepository(string connectionString) : IApplicationRepoRepository
{
    public IEnumerable<Repo> GetReposByApplicationId(int applicationId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Repo>(
            """
            SELECT r.Id, r.Name, r.Url, r.LastAnalysedAt
            FROM   Repos r
            JOIN   ApplicationRepos ar ON ar.RepoId = r.Id
            WHERE  ar.ApplicationId = @ApplicationId
            ORDER BY r.Name COLLATE NOCASE
            """,
            new { ApplicationId = applicationId });
    }

    public IEnumerable<Application> GetApplicationsForRepo(int repoId)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Application>(
            """
            SELECT a.Id, a.Name, a.Description, a.IsActive
            FROM   Applications a
            JOIN   ApplicationRepos ar ON ar.ApplicationId = a.Id
            WHERE  ar.RepoId = @RepoId
            ORDER BY a.Name COLLATE NOCASE
            """,
            new { RepoId = repoId });
    }

    public void Link(int applicationId, int repoId)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "INSERT OR IGNORE INTO ApplicationRepos (ApplicationId, RepoId) VALUES (@ApplicationId, @RepoId)",
            new { ApplicationId = applicationId, RepoId = repoId });
    }

    public void Unlink(int applicationId, int repoId)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "DELETE FROM ApplicationRepos WHERE ApplicationId = @ApplicationId AND RepoId = @RepoId",
            new { ApplicationId = applicationId, RepoId = repoId });
    }
}
