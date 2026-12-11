using Dapper;
using Npgsql;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresApplicationRepoRepository(string connectionString) : IApplicationRepoRepository
{
    public IEnumerable<Repo> GetReposByApplicationId(int applicationId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Repo>(
            """
            SELECT r.id, r.name, r.url, r.last_analysed_at AS LastAnalysedAt
            FROM   repos r
            JOIN   application_repos ar ON ar.repo_id = r.id
            WHERE  ar.application_id = @ApplicationId
            ORDER BY lower(r.name)
            """,
            new { ApplicationId = applicationId })
            .ToList();
    }

    public IEnumerable<Application> GetApplicationsForRepo(int repoId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Application>(
            """
            SELECT a.id, a.name, a.description, a.is_active AS IsActive
            FROM   applications a
            JOIN   application_repos ar ON ar.application_id = a.id
            WHERE  ar.repo_id = @RepoId
            ORDER BY lower(a.name)
            """,
            new { RepoId = repoId });
    }

    public void Link(int applicationId, int repoId)
    {
        // Equivalent of SQLite's INSERT OR IGNORE: linking twice is a no-op.
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            """
            INSERT INTO application_repos (application_id, repo_id) VALUES (@ApplicationId, @RepoId)
            ON CONFLICT DO NOTHING
            """,
            new { ApplicationId = applicationId, RepoId = repoId });
    }

    public void Unlink(int applicationId, int repoId)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            "DELETE FROM application_repos WHERE application_id = @ApplicationId AND repo_id = @RepoId",
            new { ApplicationId = applicationId, RepoId = repoId });
    }
}
