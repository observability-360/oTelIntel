using Dapper;
using Npgsql;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresApplicationRepository(string connectionString) : IApplicationRepository
{
    private const string Columns = "id, name, description, is_active AS IsActive";

    public IEnumerable<Application> GetAll()
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.Query<Application>($"SELECT {Columns} FROM applications ORDER BY lower(name)");
    }

    public Application? GetById(int id)
    {
        using var connection = new NpgsqlConnection(connectionString);
        return connection.QuerySingleOrDefault<Application>(
            $"SELECT {Columns} FROM applications WHERE id = @Id",
            new { Id = id });
    }

    public void Insert(Application app)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            "INSERT INTO applications (name, description, is_active) VALUES (@Name, @Description, @IsActive)",
            new { app.Name, app.Description, app.IsActive });
    }

    public void Update(Application app)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Execute(
            "UPDATE applications SET name = @Name, description = @Description, is_active = @IsActive WHERE id = @Id",
            new { app.Name, app.Description, app.IsActive, app.Id });
    }
}
