using FluentAssertions;
using oTelIntel.Common;
using oTelIntel.Data;
using oTelIntel.Data.Migration;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data;

/// <summary>The command's guards and output, with a fake migrator. No database needed.</summary>
public class MigrateCommandTests
{
    private sealed class FixedSettings(StorageSettings settings) : IStorageSettingsRepository
    {
        public StorageSettings Get() => settings;
        public void SaveConnectionString(StorageProvider connectionProvider, string? connectionString) { }
        public void SetProvider(StorageProvider provider) { }
    }

    private sealed class FakeMigrator(StorageProvider target) : IStorageMigrator
    {
        public StorageProvider Target => target;
        public List<string> Calls { get; } = [];
        public Result<MigrationReport> Result { get; set; } =
            Result<MigrationReport>.Success(new MigrationReport([new TableCopy("Repos", 3, 1)]));

        public Task<Result<MigrationReport>> MigrateAsync(string targetConnectionString, CancellationToken cancellationToken)
        {
            Calls.Add(targetConnectionString);
            return Task.FromResult(Result);
        }
    }

    private readonly FakeStorageConnectionTester _tester = new();
    private readonly StringWriter _output = new();

    private Task<int> Run(StorageSettings settings, FakeMigrator migrator) =>
        new MigrateCommand(new FixedSettings(settings), _tester, migrator, _output).RunAsync(CancellationToken.None);

    private static StorageSettings SavedFor(StorageProvider provider) =>
        new() { ConnectionString = "cs", ConnectionProvider = provider };

    [Theory]
    [InlineData(StorageProvider.SqlServer)]
    [InlineData(StorageProvider.Postgres)]
    public async Task RunAsync_WhenAlreadyOnAnExternalStore_Refuses(StorageProvider provider)
    {
        var migrator = new FakeMigrator(StorageProvider.SqlServer);

        var exitCode = await Run(new StorageSettings { Provider = provider, ConnectionString = "cs", ConnectionProvider = provider }, migrator);

        exitCode.Should().Be(MigrateCommand.Failure);
        _output.ToString().Should().Contain($"already set to {provider}");
        _tester.Calls.Should().BeEmpty();
        migrator.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WithoutConnectionString_RefusesNamingTheTarget()
    {
        var exitCode = await Run(new StorageSettings(), new FakeMigrator(StorageProvider.Postgres));

        exitCode.Should().Be(MigrateCommand.Failure);
        _output.ToString().Should().Contain("No PostgreSQL connection string").And.Contain("Settings page");
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer, StorageProvider.Postgres)]
    [InlineData(StorageProvider.Postgres, StorageProvider.SqlServer)]
    public async Task RunAsync_WhenConnectionStringIsForTheOtherDatabase_RefusesWithoutTestingIt(
        StorageProvider target, StorageProvider savedFor)
    {
        var migrator = new FakeMigrator(target);

        var exitCode = await Run(SavedFor(savedFor), migrator);

        exitCode.Should().Be(MigrateCommand.Failure);
        _output.ToString().Should().Contain($"is for {savedFor}, not {target.DisplayName()}");
        _tester.Calls.Should().BeEmpty();
        migrator.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenDatabaseCheckFails_RefusesWithTheReason()
    {
        _tester.Result = FakeStorageConnectionTester.Failing("Missing tables: repos.");
        var migrator = new FakeMigrator(StorageProvider.Postgres);

        var exitCode = await Run(SavedFor(StorageProvider.Postgres), migrator);

        exitCode.Should().Be(MigrateCommand.Failure);
        _output.ToString().Should().Contain("Missing tables: repos.");
        migrator.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenMigrationFails_ReportsTheReason()
    {
        var migrator = new FakeMigrator(StorageProvider.Postgres)
        {
            Result = Result<MigrationReport>.Failure(new Error(ErrorCode.Conflict, "already contains data in: repos"))
        };

        var exitCode = await Run(SavedFor(StorageProvider.Postgres), migrator);

        exitCode.Should().Be(MigrateCommand.Failure);
        _output.ToString().Should().Contain("already contains data in: repos");
    }

    [Fact]
    public async Task RunAsync_WhenCopied_ReportsCountsAndTheNextStep()
    {
        var migrator = new FakeMigrator(StorageProvider.Postgres);

        var exitCode = await Run(SavedFor(StorageProvider.Postgres), migrator);

        exitCode.Should().Be(MigrateCommand.Success);
        migrator.Calls.Should().Equal("cs");
        _output.ToString().Should().Contain("3 copied, 1 skipped").And.Contain("Use PostgreSQL after restart");
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer, "migrate-to-sqlserver")]
    [InlineData(StorageProvider.Postgres, "migrate-to-postgres")]
    public void Verb_NamesTheCommandForEachTarget(StorageProvider target, string verb)
    {
        MigrateCommand.Verb(target).Should().Be(verb);
    }
}
