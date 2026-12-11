using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerApplicationRepoRepository(string connectionString) : IApplicationRepoRepository
{
    public IEnumerable<Repo> GetReposByApplicationId(int applicationId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Repo>(
            """
            SELECT r.Id, r.Name, r.Url, r.LastAnalysedAt
            FROM   dbo.Repos r
            JOIN   dbo.ApplicationRepos ar ON ar.RepoId = r.Id
            WHERE  ar.ApplicationId = @ApplicationId
            ORDER BY r.Name
            """,
            new { ApplicationId = applicationId })
            .Select(r => { r.LastAnalysedAt = SqlServerDates.AsUtc(r.LastAnalysedAt); return r; })
            .ToList();
    }

    public IEnumerable<Application> GetApplicationsForRepo(int repoId)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Application>(
            """
            SELECT a.Id, a.Name, a.Description, a.IsActive
            FROM   dbo.Applications a
            JOIN   dbo.ApplicationRepos ar ON ar.ApplicationId = a.Id
            WHERE  ar.RepoId = @RepoId
            ORDER BY a.Name
            """,
            new { RepoId = repoId });
    }

    public void Link(int applicationId, int repoId)
    {
        // Equivalent of SQLite's INSERT OR IGNORE: linking twice is a no-op.
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO dbo.ApplicationRepos (ApplicationId, RepoId)
            SELECT @ApplicationId, @RepoId
            WHERE NOT EXISTS (SELECT 1 FROM dbo.ApplicationRepos
                              WHERE ApplicationId = @ApplicationId AND RepoId = @RepoId)
            """,
            new { ApplicationId = applicationId, RepoId = repoId });
    }

    public void Unlink(int applicationId, int repoId)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            "DELETE FROM dbo.ApplicationRepos WHERE ApplicationId = @ApplicationId AND RepoId = @RepoId",
            new { ApplicationId = applicationId, RepoId = repoId });
    }
}
