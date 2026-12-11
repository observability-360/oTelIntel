using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerRepoRepository(string connectionString) : IRepoRepository
{
    public Repo? GetById(int id)
    {
        using var connection = new SqlConnection(connectionString);
        return WithUtc(connection.QuerySingleOrDefault<Repo>(
            "SELECT Id, Name, Url, SourcePath, LastAnalysedAt FROM dbo.Repos WHERE Id = @Id",
            new { Id = id }));
    }

    public void SetLastAnalysedAt(int id, DateTime analysedAt)
    {
        var parameters = new DynamicParameters(new { Id = id });
        parameters.AddUtc("AnalysedAt", analysedAt);

        using var connection = new SqlConnection(connectionString);
        connection.Execute("UPDATE dbo.Repos SET LastAnalysedAt = @AnalysedAt WHERE Id = @Id", parameters);
    }

    public int Insert(Repo repo)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.QuerySingle<int>(
            "INSERT INTO dbo.Repos (Name, Url, SourcePath) OUTPUT INSERTED.Id VALUES (@Name, @Url, @SourcePath)",
            new { repo.Name, repo.Url, repo.SourcePath });
    }

    public void Update(Repo repo)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            "UPDATE dbo.Repos SET Name = @Name, Url = @Url, SourcePath = @SourcePath WHERE Id = @Id",
            new { repo.Name, repo.Url, repo.SourcePath, repo.Id });
    }

    public IEnumerable<Repo> GetAll()
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Repo>("SELECT Id, Name, Url, SourcePath, LastAnalysedAt FROM dbo.Repos ORDER BY Name")
            .Select(WithUtc).ToList()!;
    }

    public IReadOnlyList<Repo> GetRecentlyAnalysed(int limit)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Repo>(
            """
            SELECT TOP (@Limit) Id, Name, Url, SourcePath, LastAnalysedAt
              FROM dbo.Repos
             WHERE LastAnalysedAt IS NOT NULL
             ORDER BY LastAnalysedAt DESC
            """,
            new { Limit = limit })
            .Select(WithUtc).ToList()!;
    }

    public void Delete(int id)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute("DELETE FROM dbo.Repos WHERE Id = @Id", new { Id = id });
    }

    private static Repo? WithUtc(Repo? repo)
    {
        if (repo is not null)
            repo.LastAnalysedAt = SqlServerDates.AsUtc(repo.LastAnalysedAt);
        return repo;
    }
}
