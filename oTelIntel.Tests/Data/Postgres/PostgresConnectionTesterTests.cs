using Dapper;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using oTelIntel.Common;
using oTelIntel.Data;
using oTelIntel.Data.Postgres;

namespace oTelIntel.Tests.Data.Postgres;

/// <summary>The real tester against a real PostgreSQL.</summary>
[Collection(PostgresCollection.Name)]
public sealed class PostgresConnectionTesterTests
{
    private readonly PostgresFixture _fixture;
    private readonly PostgresConnectionTester _sut = new(NullLogger<PostgresConnectionTester>.Instance);

    public PostgresConnectionTesterTests(PostgresFixture fixture)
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

    [SkippableTheory]
    [InlineData("INSERT INTO applications (name) VALUES ('App')")]
    [InlineData("INSERT INTO repos (name, url) VALUES ('r', 'https://example.com/r.git')")]
    [InlineData("INSERT INTO clusters (name) VALUES ('prod')")]
    public async Task CheckAsync_WithRows_ReportsHasData(string insert)
    {
        SkipWithoutDocker();
        await using (var connection = new NpgsqlConnection(_fixture.ConnectionString))
            await connection.ExecuteAsync(insert);

        var result = await _sut.CheckAsync(_fixture.ConnectionString, CancellationToken.None);

        result.Value!.HasData.Should().BeTrue();
    }

    [SkippableFact]
    public async Task CheckAsync_WithoutSchema_NamesMissingTablesAndScript()
    {
        SkipWithoutDocker();
        var empty = await _fixture.CreateDatabaseAsync(UniqueName(), applySchema: false);

        var result = await _sut.CheckAsync(empty, CancellationToken.None);

        result.Error!.Code.Should().Be(ErrorCode.ValidationFailure);
        result.Error.Message.Should().Contain("Missing tables").And.Contain("applications").And.Contain("001_app_schema.sql");
    }

    [SkippableFact]
    public async Task CheckAsync_WithTablesInAnotherSchema_ReportsThemMissing()
    {
        // The repositories use unqualified names, so tables outside the login's schema are no use.
        SkipWithoutDocker();
        var cs = await _fixture.CreateDatabaseAsync(UniqueName(), applySchema: false);
        await using (var connection = new NpgsqlConnection(cs))
            await connection.ExecuteAsync("CREATE SCHEMA elsewhere");
        var elsewhere = new NpgsqlConnectionStringBuilder(cs) { SearchPath = "elsewhere" }.ConnectionString;
        await PostgresFixture.ApplyScriptAsync(elsewhere, "001_app_schema.sql");

        var result = await _sut.CheckAsync(cs, CancellationToken.None);

        result.Error!.Message.Should().Contain("Missing tables");
    }

    [SkippableFact]
    public async Task CheckAsync_WithWrongPassword_ShowsOnlyTheSqlState()
    {
        SkipWithoutDocker();
        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString) { Password = "WrongPassword123" };

        var result = await _sut.CheckAsync(builder.ConnectionString, CancellationToken.None);

        result.Error!.Code.Should().Be(ErrorCode.DatabaseUnavailable);
        result.Error.Message.Should().Contain("28P01") // invalid_password
            .And.NotContain(builder.Username!)
            .And.NotContain(builder.Database!)
            .And.NotContain("WrongPassword123");
    }

    [Fact]
    public async Task CheckAsync_WhenNothingListens_ReturnsDatabaseUnavailableWithoutDetails()
    {
        // Port 1 on loopback refuses at once, so no Docker or network is needed.
        var result = await _sut.CheckAsync("Host=127.0.0.1;Port=1;Username=otel;Password=SuperSecret123;Timeout=5", CancellationToken.None);

        result.Error!.Code.Should().Be(ErrorCode.DatabaseUnavailable);
        result.Error.Message.Should().Be("Could not connect to PostgreSQL. See the application log for details.");
    }

    [Fact]
    public async Task CheckAsync_WithInvalidConnectionString_ReturnsValidationFailureWithoutSecret()
    {
        var result = await _sut.CheckAsync("Host=pg;Password=SuperSecret123;NotAKeyword=1", CancellationToken.None);

        result.Error!.Code.Should().Be(ErrorCode.ValidationFailure);
        result.Error.Message.Should().NotContain("SuperSecret123");
    }
}
