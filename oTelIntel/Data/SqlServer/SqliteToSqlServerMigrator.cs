using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using oTelIntel.Common;
using oTelIntel.Data.Migration;
using oTelIntel.Models;

namespace oTelIntel.Data.SqlServer;

/// <summary>
/// One-off copy of the application data from local SQLite into an empty SQL Server database. Ids
/// are kept with IDENTITY_INSERT, which also moves each identity past the highest copied id.
/// </summary>
public class SqliteToSqlServerMigrator(string sqliteConnectionString) : IStorageMigrator
{
    public StorageProvider Target => StorageProvider.SqlServer;

    public async Task<Result<MigrationReport>> MigrateAsync(string targetConnectionString, CancellationToken cancellationToken)
    {
        await using var target = new SqlConnection(targetConnectionString);
        await target.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await target.BeginTransactionAsync(cancellationToken);

        try
        {
            // Inside the transaction, so nothing can be written between the check and the copy.
            var nonEmpty = new List<string>();
            foreach (var table in SqliteMigrationSource.Tables)
                if (await target.ExecuteScalarAsync<int>(new CommandDefinition(
                        $"SELECT COUNT(*) FROM dbo.[{table.Name}] WITH (TABLOCKX, HOLDLOCK)", transaction: transaction,
                        cancellationToken: cancellationToken)) > 0)
                    nonEmpty.Add(table.Name);

            if (nonEmpty.Count > 0)
                return Result<MigrationReport>.Failure(new Error(ErrorCode.Conflict,
                    $"The SQL Server database already contains data in: {string.Join(", ", nonEmpty)}. " +
                    "The migration only copies into empty tables, so it cannot create duplicates."));

            var copies = new List<TableCopy>();
            await foreach (var source in new SqliteMigrationSource(sqliteConnectionString).ReadAllAsync(cancellationToken))
                copies.Add(await WriteAsync(target, transaction, source, cancellationToken));

            await transaction.CommitAsync(cancellationToken);
            return Result<MigrationReport>.Success(new MigrationReport(copies));
        }
        catch (SqlException ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            // Shown on the operator's console, not in an HTTP response, so the full driver message
            // is included: it names the table and column that failed.
            return Result<MigrationReport>.Failure(new Error(ErrorCode.DatabaseUnavailable,
                $"Nothing was copied. SQL Server error {ex.Number}: {ex.Message}", ex));
        }
    }

    private static async Task<TableCopy> WriteAsync(
        SqlConnection target, SqlTransaction transaction, SourceRows source, CancellationToken ct)
    {
        var table = source.Table;
        var insert = $"INSERT INTO dbo.[{table.Name}] ({string.Join(", ", table.Columns)}) " +
                     $"VALUES ({string.Join(", ", table.Columns.Select(c => "@" + c))})";

        if (table.Identity)
            await target.ExecuteAsync(new CommandDefinition($"SET IDENTITY_INSERT dbo.[{table.Name}] ON", transaction: transaction, cancellationToken: ct));

        foreach (var row in source.Rows)
            await target.ExecuteAsync(new CommandDefinition(insert, ToParameters(row), transaction, cancellationToken: ct));

        if (table.Identity)
            await target.ExecuteAsync(new CommandDefinition($"SET IDENTITY_INSERT dbo.[{table.Name}] OFF", transaction: transaction, cancellationToken: ct));

        return new TableCopy(table.Name, source.Rows.Count, source.Skipped);
    }

    private static DynamicParameters ToParameters(IReadOnlyDictionary<string, object?> row)
    {
        var parameters = new DynamicParameters();
        foreach (var (column, value) in row)
        {
            // Dapper's default for DateTime is SQL Server's datetime, which rounds to 1/300 s.
            if (value is DateTime)
                parameters.Add(column, value, DbType.DateTime2);
            else
                parameters.Add(column, value);
        }
        return parameters;
    }
}
