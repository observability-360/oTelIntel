using System.Data;
using System.Text.Json;
using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using oTelIntel.Data.SqlServer;

namespace oTelIntel.Tests.Data.SqlServer;

/// <summary>
/// db/sqlserver/003_verification_details.sql against a database that only has 002 applied and
/// holds runs in the old ResultJson column, as the app serialised them.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class VerificationDetailsScriptTests(SqlServerFixture fixture)
{
    private static readonly DateTime ScanAt = new DateTime(2026, 7, 1, 12, 30, 15, DateTimeKind.Utc).AddTicks(1234567);

    private const string Script = "003_verification_details.sql";

    /// <summary>Run 1 holds a full result, run 2 JSON that cannot be read. Returns the connection string.</summary>
    private async Task<string> DatabaseWithResultJsonAsync()
    {
        Skip.If(fixture.UnavailableReason is not null, fixture.UnavailableReason);
        var cs = await fixture.CreateDatabaseAsync($"details_{Guid.NewGuid():N}", applySchema: false);
        await SqlServerFixture.ApplyScriptAsync(cs, "002_app_schema.sql");

        await using var connection = new SqlConnection(cs);
        await connection.ExecuteAsync(
            """
            INSERT INTO dbo.Applications (Name) VALUES (N'App');
            INSERT INTO dbo.Clusters (Name) VALUES (N'one'), (N'two');
            INSERT INTO dbo.Verifications (ApplicationId, ClusterId, VerifiedAt, Success, ResultJson)
            VALUES (1, 1, @VerifiedAt, 0, @Full),
                   (1, 2, @VerifiedAt, 1, N'not json');
            """,
            Parameters());
        return cs;

        // datetime2: Dapper's default datetime type would round VerifiedAt to about 3 ms.
        static DynamicParameters Parameters()
        {
            var parameters = new DynamicParameters(new { Full = JsonSerializer.Serialize(VerificationRuns.Full(ScanAt)) });
            parameters.Add("VerifiedAt", ScanAt, DbType.DateTime2);
            return parameters;
        }
    }

    private static async Task<int> DetailRowsAsync(string cs)
    {
        await using var connection = new SqlConnection(cs);
        return await connection.ExecuteScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM dbo.VerificationServices) + (SELECT COUNT(*) FROM dbo.VerificationServiceIssues)" +
            "     + (SELECT COUNT(*) FROM dbo.VerificationCollectorItems)");
    }

    [SkippableFact]
    public async Task Script_MovesEveryDetailIntoTables()
    {
        var cs = await DatabaseWithResultJsonAsync();

        await SqlServerFixture.ApplyScriptAsync(cs, Script);

        new SqlServerVerificationRepository(cs).GetLatest(1, 1)!.Result
            .Should().BeEquivalentTo(VerificationRuns.Full(ScanAt), o => o.WithStrictOrdering());
    }

    [SkippableFact]
    public async Task Script_KeepsRunWithUnreadableJson_WithoutDetails()
    {
        var cs = await DatabaseWithResultJsonAsync();

        await SqlServerFixture.ApplyScriptAsync(cs, Script);

        var unreadable = new SqlServerVerificationRepository(cs).GetLatest(1, 2)!;
        unreadable.Success.Should().BeTrue();
        unreadable.Result.Services.Should().BeEmpty();
    }

    [SkippableFact]
    public async Task Script_DropsResultJson()
    {
        var cs = await DatabaseWithResultJsonAsync();

        await SqlServerFixture.ApplyScriptAsync(cs, Script);

        await using var connection = new SqlConnection(cs);
        (await connection.ExecuteScalarAsync<int?>("SELECT COL_LENGTH(N'dbo.Verifications', N'ResultJson')"))
            .Should().BeNull();
    }

    [SkippableFact]
    public async Task Script_RunTwice_DoesNotDuplicateDetails()
    {
        var cs = await DatabaseWithResultJsonAsync();
        await SqlServerFixture.ApplyScriptAsync(cs, Script);
        var once = await DetailRowsAsync(cs);

        await SqlServerFixture.ApplyScriptAsync(cs, Script);

        once.Should().Be(11);
        (await DetailRowsAsync(cs)).Should().Be(once);
    }

    [SkippableFact]
    public async Task Script_OnVerificationServicesWithoutCounts_AddsBigintCountColumns()
    {
        Skip.If(fixture.UnavailableReason is not null, fixture.UnavailableReason);
        var cs = await fixture.CreateDatabaseAsync($"counts_{Guid.NewGuid():N}", applySchema: false);
        await SqlServerFixture.ApplyScriptAsync(cs, "002_app_schema.sql");
        await using var connection = new SqlConnection(cs);
        // VerificationServices as an earlier 003 created it, before the Count columns existed.
        await connection.ExecuteAsync(
            """
            CREATE TABLE dbo.VerificationServices (
                Id                     int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                VerificationId         int            NOT NULL REFERENCES dbo.Verifications (Id) ON DELETE CASCADE,
                Seq                    int            NOT NULL,
                ServiceName            nvarchar(255)  NOT NULL,
                OtelServiceName        nvarchar(255)  NULL,
                HasTraces              bit            NOT NULL,
                HasMetrics             bit            NOT NULL,
                HasLogs                bit            NOT NULL,
                FoundInCluster         bit            NOT NULL,
                K8sServiceName         nvarchar(253)  NULL,
                OtelEndpoint           nvarchar(1000) NULL,
                K8sOtelServiceName     nvarchar(1000) NULL,
                OtelEndpointConfigured bit            NOT NULL,
                EmittingTraces         bit            NULL,
                EmittingMetrics        bit            NULL,
                EmittingLogs           bit            NULL,
                TracesConfirmedAt      datetime2(7)   NULL,
                MetricsConfirmedAt     datetime2(7)   NULL,
                LogsConfirmedAt        datetime2(7)   NULL,
                UNIQUE (VerificationId, Seq)
            );
            """);

        await SqlServerFixture.ApplyScriptAsync(cs, Script);

        (await connection.QueryAsync<string>(
                """
                SELECT c.name FROM sys.columns c
                WHERE  c.object_id = OBJECT_ID(N'dbo.VerificationServices')
                  AND  c.name IN (N'TracesCount', N'MetricsCount', N'LogsCount')
                  AND  TYPE_NAME(c.system_type_id) = N'bigint' AND c.is_nullable = 1
                """))
            .Should().BeEquivalentTo("TracesCount", "MetricsCount", "LogsCount");
    }
}
