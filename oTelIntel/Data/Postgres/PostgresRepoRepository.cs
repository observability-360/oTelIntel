using Dapper;
using Npgsql;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresRepoRepository(string connectionString) : IRepoRepository
{
    private const string Columns = "id, name, url, source_path AS SourcePath, last_analysed_at AS LastAnalysedAt";

    public Repo? GetById(int id)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.QuerySingleOrDefault<Repo>(
            $"SELECT {Columns} FROM repos WHERE id = @Id",
            new { Id = id });
    }

    public void SetLastAnalysedAt(int id, DateTime analysedAt)
    {
        var parameters = new DynamicParameters(new { Id = id });
        parameters.AddUtc("AnalysedAt", analysedAt);

        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute("UPDATE repos SET last_analysed_at = @AnalysedAt WHERE id = @Id", parameters);
    }

    public int Insert(Repo repo)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.QuerySingle<int>(
            "INSERT INTO repos (name, url, source_path) VALUES (@Name, @Url, @SourcePath) RETURNING id",
            new { repo.Name, repo.Url, repo.SourcePath });
    }

    public void Update(Repo repo)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            "UPDATE repos SET name = @Name, url = @Url, source_path = @SourcePath WHERE id = @Id",
            new { repo.Name, repo.Url, repo.SourcePath, repo.Id });
    }

    public IEnumerable<Repo> GetAll()
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Repo>($"SELECT {Columns} FROM repos ORDER BY lower(name)").ToList();
    }

    public IReadOnlyList<Repo> GetRecentlyAnalysed(int limit)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Repo>(
            $"""
            SELECT {Columns}
              FROM repos
             WHERE last_analysed_at IS NOT NULL
             ORDER BY last_analysed_at DESC
             LIMIT @Limit
            """,
            new { Limit = limit })
            .ToList();
    }

    public void Delete(int id)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute("DELETE FROM repos WHERE id = @Id", new { Id = id });
    }
}
