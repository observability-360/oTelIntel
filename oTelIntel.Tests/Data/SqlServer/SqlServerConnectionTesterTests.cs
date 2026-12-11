using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using oTelIntel.Common;
using oTelIntel.Data;
using oTelIntel.Data.SqlServer;

namespace oTelIntel.Tests.Data.SqlServer;

/// <summary>The real tester against a real SQL Server, plus the DBA script's handling of the old export table.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerConnectionTesterTests
{
    private readonly SqlServerFixture _fixture;
    private readonly SqlServerConnectionTester _sut = new(NullLogger<SqlServerConnectionTester>.Instance);

    public SqlServerConnectionTesterTests(SqlServerFixture fixture)
    {
        _fixture = fixture;
        if (fixture.UnavailableReason is null)
            fixture.Reset();
    }

    private void SkipWithoutDocker() => Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason);

    private static string UniqueName() => $"db_{Guid.NewGuid():N}";

    [SkippableFact]
    public async Task CheckAsync_WithSchemaAndNoRows_ReportsEmpty()
    {
        SkipWithoutDocker();

        var result = await _sut.CheckAsync(_fixture.ConnectionString, CancellationToken.None);

        result.Should().Be(Result<StorageDatabaseState>.Success(new StorageDatabaseState(HasData: false)));
    }

    [SkippableFact]
    public async Task CheckAsync_WithRows_ReportsHasData()
    {
        SkipWithoutDocker();
        await using (var connection = new SqlConnection(_fixture.ConnectionString))
            await connection.ExecuteAsync("INSERT INTO dbo.Applications (Name) VALUES (N'App')");

        var result = await _sut.CheckAsync(_fixture.ConnectionString, CancellationToken.None);

        result.Value!.HasData.Should().BeTrue();
    }

    [SkippableFact]
    public async Task CheckAsync_WithoutSchema_NamesMissingTablesAndScript()
    {
        SkipWithoutDocker();
        var empty = await _fixture.CreateDatabaseAsync(UniqueName(), applySchema: false);

        var result = await _sut.CheckAsync(empty, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("Missing tables").And.Contain("002_app_schema.sql");
    }

    [SkippableFact]
    public async Task CheckAsync_WithoutVerificationDetailsScript_NamesTheDetailTablesAndScript()
    {
        SkipWithoutDocker();
        var cs = await _fixture.CreateDatabaseAsync(UniqueName(), applySchema: false);
        await SqlServerFixture.ApplyScriptAsync(cs, "002_app_schema.sql");

        var result = await _sut.CheckAsync(cs, CancellationToken.None);

        result.Error!.Message.Should().Contain("VerificationServices").And.Contain("003_verification_details.sql");
    }

    [SkippableFact]
    public async Task CheckAsync_WithInvalidConnectionString_ReturnsValidationFailureWithoutSecret()
    {
        SkipWithoutDocker();

        var result = await _sut.CheckAsync("Server=sql;Password=SuperSecret123;NotAKeyword=1", CancellationToken.None);

        result.Error!.Code.Should().Be(ErrorCode.ValidationFailure);
        result.Error.Message.Should().NotContain("SuperSecret123");
    }

    [SkippableFact]
    public async Task SchemaScript_RenamesOldExportTable_KeepsItsRows_AndCreatesTheAppTable()
    {
        SkipWithoutDocker();
        var cs = await _fixture.CreateDatabaseAsync(UniqueName(), applySchema: false);
        await using (var connection = new SqlConnection(cs))
            await connection.ExecuteAsync(
                """
                CREATE TABLE dbo.Verifications (
                    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Verifications PRIMARY KEY,
                    ExportTimeStamp datetime2(3) NOT NULL, ApplicationId int NOT NULL,
                    ClusterName nvarchar(150) NOT NULL, ServiceName nvarchar(150) NOT NULL, TelemetryFound bit NULL);
                INSERT INTO dbo.Verifications (ExportTimeStamp, ApplicationId, ClusterName, ServiceName, TelemetryFound)
                VALUES (SYSUTCDATETIME(), 1, N'prod', N'api', 1);
                """);

        await SqlServerFixture.ApplySchemaAsync(cs);
        await SqlServerFixture.ApplySchemaAsync(cs); // re-runnable

        await using (var connection = new SqlConnection(cs))
            (await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.VerificationExports_PoC")).Should().Be(1);
        (await _sut.CheckAsync(cs, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [SkippableFact]
    public async Task CheckAsync_WhenVerificationsIsTheOldExportTable_SaysToRunTheScript()
    {
        SkipWithoutDocker();
        var cs = await _fixture.CreateDatabaseAsync(UniqueName(), applySchema: true);
        // The old table is recognised by its ExportTimeStamp column. Adding the column rather than
        // recreating the table, because the detail tables' foreign keys stop it being dropped.
        await using (var connection = new SqlConnection(cs))
            await connection.ExecuteAsync("ALTER TABLE dbo.Verifications ADD ExportTimeStamp datetime2 NULL");

        var result = await _sut.CheckAsync(cs, CancellationToken.None);

        result.Error!.Message.Should().Contain("old export table");
    }
}
