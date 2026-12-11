using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Common;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

public class SqlServerConnectionTester(ILogger<SqlServerConnectionTester> logger) : IStorageConnectionTester
{
    public StorageProvider Provider => StorageProvider.SqlServer;

    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(15);

    public static readonly IReadOnlyList<string> RequiredTables =
        ["Applications", "Repos", "ApplicationRepos", "Services", "Clusters", "ApplicationClusters", "Verifications",
         "VerificationServices", "VerificationServiceIssues", "VerificationCollectorItems"];

    public async Task<Result<StorageDatabaseState>> CheckAsync(string connectionString, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(OperationTimeout);

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(timeout.Token);

            var found = (await connection.QueryAsync<string>(new CommandDefinition(
                "SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo') AND name IN @Names",
                new { Names = RequiredTables }, cancellationToken: timeout.Token))).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var missing = RequiredTables.Where(t => !found.Contains(t)).ToList();
            if (missing.Count > 0)
                return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.ValidationFailure,
                    $"Missing tables: {string.Join(", ", missing)}. Run db/sqlserver/002_app_schema.sql and then " +
                    "003_verification_details.sql against this database."));

            // An older proof-of-concept table with the same name has a different shape.
            var isLegacyExportTable = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT CAST(CASE WHEN COL_LENGTH(N'dbo.Verifications', N'ExportTimeStamp') IS NULL THEN 0 ELSE 1 END AS bit)",
                cancellationToken: timeout.Token));
            if (isLegacyExportTable)
                return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.ValidationFailure,
                    "dbo.Verifications is the old export table. Run db/sqlserver/002_app_schema.sql, which renames it."));

            // Reading the tables also confirms the login has SELECT on them.
            var hasData = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                """
                SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.Applications)
                                   OR EXISTS (SELECT 1 FROM dbo.Repos)
                                   OR EXISTS (SELECT 1 FROM dbo.Clusters)
                                 THEN 1 ELSE 0 END AS bit)
                """,
                cancellationToken: timeout.Token));

            return Result<StorageDatabaseState>.Success(new StorageDatabaseState(hasData));
        }
        catch (ArgumentException ex)
        {
            logger.LogWarning(ex, "SQL Server connection string is invalid");
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.ValidationFailure, "The connection string is invalid.", ex));
        }
        catch (SqlException ex)
        {
            // Driver messages can include server and login details, so only the number is shown.
            logger.LogWarning(ex, "SQL Server check failed with error {SqlErrorNumber}", ex.Number);
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.DatabaseUnavailable,
                $"SQL Server returned error {ex.Number}. See the application log for details.", ex));
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "SQL Server check timed out after {TimeoutSeconds}s", OperationTimeout.TotalSeconds);
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.DatabaseUnavailable,
                $"SQL Server did not respond within {OperationTimeout.TotalSeconds:0}s.", ex));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "SQL Server check failed");
            return Result<StorageDatabaseState>.Failure(new Error(ErrorCode.Unknown,
                "The check could not be completed. See the application log for details.", ex));
        }
    }
}
