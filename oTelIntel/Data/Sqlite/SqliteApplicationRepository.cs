using Dapper;
using Microsoft.Data.Sqlite;
using oTelIntel.Models;

namespace oTelIntel.Data.Sqlite;

public class SqliteApplicationRepository(string connectionString) : IApplicationRepository
{
    public IEnumerable<Application> GetAll()
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.Query<Application>(
            // NOCASE matches SQL Server's default collation, so both providers list names alphabetically.
            "SELECT Id, Name, Description, IsActive FROM Applications ORDER BY Name COLLATE NOCASE");
    }

    public Application? GetById(int id)
    {
        using var connection = new SqliteConnection(connectionString);
        return connection.QuerySingleOrDefault<Application>(
            "SELECT Id, Name, Description, IsActive FROM Applications WHERE Id = @Id",
            new { Id = id });
    }

    public void Insert(Application app)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "INSERT INTO Applications (Name, Description, IsActive) VALUES (@Name, @Description, @IsActive)",
            new { app.Name, app.Description, app.IsActive });
    }

    public void Update(Application app)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Execute(
            "UPDATE Applications SET Name = @Name, Description = @Description, IsActive = @IsActive WHERE Id = @Id",
            new { app.Name, app.Description, app.IsActive, app.Id });
    }
}
