using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

public class SqliteRepoRepository(string connectionString) : IRepoRepository
{
    public Repo? GetById(int id)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.QuerySingleOrDefault<Repo>(
            "SELECT Id, Name, Url, SourcePath, LastAnalysedAt FROM Repos WHERE Id = @Id",
            new { Id = id });
    }

    public void SetLastAnalysedAt(int id, DateTime analysedAt)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "UPDATE Repos SET LastAnalysedAt = @AnalysedAt WHERE Id = @Id",
            new { AnalysedAt = analysedAt.ToString("o"), Id = id });
    }

    public int Insert(Repo repo)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.QuerySingle<int>(
            "INSERT INTO Repos (Name, Url, SourcePath) VALUES (@Name, @Url, @SourcePath); SELECT last_insert_rowid();",
            new { repo.Name, repo.Url, repo.SourcePath });
    }

    public void Update(Repo repo)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "UPDATE Repos SET Name = @Name, Url = @Url, SourcePath = @SourcePath WHERE Id = @Id",
            new { repo.Name, repo.Url, repo.SourcePath, repo.Id });
    }

    public IEnumerable<Repo> GetAll()
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Repo>(
            "SELECT Id, Name, Url, SourcePath, LastAnalysedAt FROM Repos ORDER BY Name COLLATE NOCASE");
    }

    public IReadOnlyList<Repo> GetRecentlyAnalysed(int limit)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Repo>(
            """
            SELECT Id, Name, Url, SourcePath, LastAnalysedAt
              FROM Repos
             WHERE LastAnalysedAt IS NOT NULL
             ORDER BY LastAnalysedAt DESC
             LIMIT @Limit
            """,
            new { Limit = limit }).ToList();
    }

    public void Delete(int id)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute("DELETE FROM Repos WHERE Id = @Id", new { Id = id });
    }
}
