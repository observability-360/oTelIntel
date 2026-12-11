using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerApplicationRepository(string connectionString) : IApplicationRepository
{
    public IEnumerable<Application> GetAll()
    {
        using var connection = new SqlConnection(connectionString);
        return connection.Query<Application>(
            "SELECT Id, Name, Description, IsActive FROM dbo.Applications ORDER BY Name");
    }

    public Application? GetById(int id)
    {
        using var connection = new SqlConnection(connectionString);
        return connection.QuerySingleOrDefault<Application>(
            "SELECT Id, Name, Description, IsActive FROM dbo.Applications WHERE Id = @Id",
            new { Id = id });
    }

    public void Insert(Application app)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            "INSERT INTO dbo.Applications (Name, Description, IsActive) VALUES (@Name, @Description, @IsActive)",
            new { app.Name, app.Description, app.IsActive });
    }

    public void Update(Application app)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Execute(
            "UPDATE dbo.Applications SET Name = @Name, Description = @Description, IsActive = @IsActive WHERE Id = @Id",
            new { app.Name, app.Description, app.IsActive, app.Id });
    }
}
