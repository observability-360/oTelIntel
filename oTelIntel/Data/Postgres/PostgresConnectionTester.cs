using Dapper;
using Npgsql;
using oTelIntel.Common;
using oTelIntel.Models;

namespace oTelIntel.Data.Postgres;

public class PostgresConnectionTester(ILogger<PostgresConnectionTester> logger) : IStorageConnectionTester
{
    public StorageProvider Provider => StorageProvider.Postgres;

    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(15);

    public static readonly IReadOnlyList<string> RequiredTables =
        ["applications", "repos", "application_repos", "services", "clusters", "application_clusters", "verifications",
         "verification_services", "verification_service_issues", "verification_collector_items"];

    public async Task<Result<StorageDatabaseState>> CheckAsync(string connectionString, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(OperationTimeout);

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(timeout.Token);

            // The repositories use unqualified names, so the tables must be in the login's current schema.
            // information_schema only lists tables the login has a privilege on, so no access looks missing too.
            var found = (await connection.QueryAsync<string>(new CommandDefinition(
                """
                SELECT table_name FROM information_schema.tables
                WHERE  table_schema = current_schema() AND table_name = ANY(@Names)
                """,
                new { Names = RequiredTables.ToArray() }, cancellationToken: timeout.Token))).ToHashSet();

            var missing = RequiredTables.Where(t => !found.Contains(t)).ToList();
            if (missing.Count > 0)
                return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.ValidationFailure,
                    $"Missing tables, or no access to them: {string.Join(", ", missing)}. " +
                    "Run db/postgres/001_app_schema.sql against this database, in the login's default schema."));

            // Reading the tables also confirms the login has SELECT on them.
            var hasData = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                """
                SELECT EXISTS (SELECT 1 FROM applications)
                    OR EXISTS (SELECT 1 FROM repos)
                    OR EXISTS (SELECT 1 FROM clusters)
                """,
                cancellationToken: timeout.Token));

            return Result<StorageDatabaseState>.Success(new StorageDatabaseState(hasData));
        }
        catch (ArgumentException ex)
        {
            logger.LogWarning(ex, "PostgreSQL connection string is invalid");
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.ValidationFailure, "The connection string is invalid.", ex));
        }
        catch (PostgresException ex)
        {
            // Server messages can include database, schema and login names, so only the code is shown.
            logger.LogWarning(ex, "PostgreSQL check failed with SQLSTATE {SqlState}", ex.SqlState);
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.DatabaseUnavailable,
                $"PostgreSQL returned error {ex.SqlState}. See the application log for details.", ex));
        }
        catch (NpgsqlException ex)
        {
            // Raised before the server answers: unreachable host, refused connection, TLS failure.
            logger.LogWarning(ex, "Could not connect to PostgreSQL");
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.DatabaseUnavailable,
                "Could not connect to PostgreSQL. See the application log for details.", ex));
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "PostgreSQL check timed out after {TimeoutSeconds}s", OperationTimeout.TotalSeconds);
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.DatabaseUnavailable,
                $"PostgreSQL did not respond within {OperationTimeout.TotalSeconds:0}s.", ex));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "PostgreSQL check failed");
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.Unknown,
                "The check could not be completed. See the application log for details.", ex));
        }
    }
}
