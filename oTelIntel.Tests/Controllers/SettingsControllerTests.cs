using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using oTelIntel.Common;
using oTelIntel.Controllers;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Data.SqlServer;
using oTelIntel.Models;
using oTelIntel.Security;
using oTelIntel.Tests.Data;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.Controllers;

public sealed class SettingsControllerTests : IDisposable
{
    private const string ValidConnectionString = "Server=sql.example.com;Database=otel;Encrypt=True";

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    private readonly SqliteConnection _keepAlive;
    private readonly string _cs;
    private readonly SqliteStorageSettingsRepository _settings;
    private readonly FakeStorageConnectionTester _tester = new(StorageProvider.SqlServer);
    private readonly FakeStorageConnectionTester _postgresTester = new(StorageProvider.Postgres);

    public SettingsControllerTests()
    {
        _cs = $"Data Source=SettingsControllerTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(_cs);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(_cs);
        _settings = new SqliteStorageSettingsRepository(_cs, new DataProtectionSecretProtector(new EphemeralDataProtectionProvider()));
    }

    public void Dispose() => _keepAlive.Dispose();

    private SettingsController Controller(StorageProvider runningOn = StorageProvider.Sqlite)
    {
        var protector = new DataProtectionSecretProtector(new EphemeralDataProtectionProvider());
        return new SettingsController(
            _settings,
            new StorageSelection(runningOn, runningOn == StorageProvider.Sqlite ? null : ValidConnectionString),
            new StorageConnectionTesters([_tester, _postgresTester]),
            new SqliteApplicationRepository(_cs),
            new SqliteRepoRepository(_cs),
            new ClusterRepository(new SqliteClusterMetadataRepository(_cs), new SqliteClusterSecretRepository(_cs, protector)))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider())
        };
    }

    private static StorageSettingsViewModel ModelOf(IActionResult result) =>
        (StorageSettingsViewModel)((ViewResult)result).Model!;

    private void AddLocalApplication() =>
        new SqliteApplicationRepository(_cs).Insert(new Application { Name = "Existing" });

    // ── Index ──

    [Fact]
    public void Index_ByDefault_ShowsSqliteAndAllowsEditing()
    {
        var model = ModelOf(Controller().Index());

        model.ActiveProvider.Should().Be(StorageProvider.Sqlite);
        model.CanEditConnection.Should().BeTrue();
        model.RestartPending.Should().BeFalse();
    }

    [Fact]
    public void Index_NeverSendsSavedConnectionStringToView()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);

        var model = ModelOf(Controller().Index());

        model.HasConnectionString.Should().BeTrue();
        model.ConnectionString.Should().BeNull();
    }

    [Fact]
    public void Index_AfterSwitchBeforeRestart_ShowsRestartPending()
    {
        _settings.SetProvider(StorageProvider.SqlServer);

        var model = ModelOf(Controller().Index());

        model.RestartPending.Should().BeTrue();
        model.CanEditConnection.Should().BeFalse();
    }

    // ── SaveConnectionString ──

    [Fact]
    public void SaveConnectionString_WithValidValue_SavesTrimmed()
    {
        var result = Controller().SaveConnectionString(new StorageSettingsViewModel { ConnectionProvider = StorageProvider.SqlServer, ConnectionString = $"  {ValidConnectionString}  " });

        result.Should().BeOfType<RedirectToActionResult>();
        _settings.Get().ConnectionString.Should().Be(ValidConnectionString);
    }

    [Fact]
    public void SaveConnectionString_WithInvalidValue_ReturnsViewWithErrorAndDoesNotEchoIt()
    {
        var sut = Controller();

        var result = sut.SaveConnectionString(new StorageSettingsViewModel { ConnectionProvider = StorageProvider.SqlServer, ConnectionString = "Server=sql;Password=SuperSecret123;NotAKeyword=1" });

        sut.ModelState.IsValid.Should().BeFalse();
        ModelOf(result).ConnectionString.Should().BeNull();
        _settings.Get().HasConnectionString.Should().BeFalse();
    }

    [Fact]
    public void SaveConnectionString_WithInsecureValue_SavesAndWarns()
    {
        var sut = Controller();

        sut.SaveConnectionString(new StorageSettingsViewModel { ConnectionProvider = StorageProvider.SqlServer, ConnectionString = "Server=sql;Encrypt=False" });

        _settings.Get().HasConnectionString.Should().BeTrue();
        sut.TempData["Warning"].Should().NotBeNull();
    }

    [Fact]
    public void SaveConnectionString_WhenRunningOnSqlServer_IsRefused()
    {
        var sut = Controller(runningOn: StorageProvider.SqlServer);

        sut.SaveConnectionString(new StorageSettingsViewModel { ConnectionProvider = StorageProvider.SqlServer, ConnectionString = ValidConnectionString });

        _settings.Get().HasConnectionString.Should().BeFalse();
        sut.TempData["Warning"].Should().NotBeNull();
    }

    // ── TestConnection ──

    [Fact]
    public async Task TestConnection_WithoutSavedString_DoesNotCallSqlServer()
    {
        await Controller().TestConnection(CancellationToken.None);

        _tester.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task TestConnection_ReportsSafeFailureMessage()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);
        _tester.Result = FakeStorageConnectionTester.Failing("SQL Server returned error 53.");
        var sut = Controller();

        await sut.TestConnection(CancellationToken.None);

        _tester.Calls.Should().Equal(ValidConnectionString);
        sut.TempData["Warning"].Should().Be("Connection test failed. SQL Server returned error 53.");
    }

    // ── UseExternal ──

    [Fact]
    public async Task UseExternal_WithoutConnectionString_DoesNotSwitch()
    {
        await Controller().UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Sqlite);
    }

    [Fact]
    public async Task UseExternal_WhenCheckFails_DoesNotSwitch()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);
        _tester.Result = FakeStorageConnectionTester.Failing("Missing tables: Repos.");

        await Controller().UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Sqlite);
    }

    [Fact]
    public async Task UseExternal_WithLocalDataAndEmptySqlServer_RefusesAndPointsToMigration()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);
        AddLocalApplication();
        var sut = Controller();

        await sut.UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Sqlite);
        sut.TempData["Warning"].Should().BeOfType<string>().Which.Should().Contain("migrate-to-sqlserver");
    }

    [Fact]
    public async Task UseExternal_WithLocalDataAndPopulatedSqlServer_Switches()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);
        AddLocalApplication();
        _tester.Result = Result<StorageDatabaseState>.Success(new StorageDatabaseState(HasData: true));

        await Controller().UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.SqlServer);
    }

    [Fact]
    public async Task UseExternal_FreshInstallWithEmptySqlServer_Switches()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);

        await Controller().UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.SqlServer);
    }

    // ── CancelSwitch ──

    [Fact]
    public void CancelSwitch_BeforeRestart_RevertsToSqlite()
    {
        _settings.SetProvider(StorageProvider.SqlServer);

        Controller().CancelSwitch();

        _settings.Get().Provider.Should().Be(StorageProvider.Sqlite);
    }

    [Fact]
    public void CancelSwitch_WhenAlreadyRunningOnSqlServer_DoesNothing()
    {
        _settings.SetProvider(StorageProvider.SqlServer);

        Controller(runningOn: StorageProvider.SqlServer).CancelSwitch();

        _settings.Get().Provider.Should().Be(StorageProvider.SqlServer);
    }

    [Fact]
    public void CancelSwitch_WhenRunningOnPostgres_DoesNothing()
    {
        _settings.SetProvider(StorageProvider.Postgres);

        Controller(runningOn: StorageProvider.Postgres).CancelSwitch();

        _settings.Get().Provider.Should().Be(StorageProvider.Postgres);
    }

    [Fact]
    public async Task UseExternal_WhenRunningOnPostgres_DoesNotSwitchOrContactSqlServer()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);
        _settings.SetProvider(StorageProvider.Postgres);

        await Controller(runningOn: StorageProvider.Postgres).UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Postgres);
        _tester.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task UseExternal_WhenAPostgresSwitchIsPending_DoesNotReplaceIt()
    {
        _settings.SaveConnectionString(StorageProvider.SqlServer, ValidConnectionString);
        _settings.SetProvider(StorageProvider.Postgres);

        await Controller().UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Postgres);
    }

    // ── PostgreSQL ──

    private const string ValidPostgresConnectionString = "Host=pg.example.com;Database=otel;SSL Mode=VerifyFull";

    [Fact]
    public void SaveConnectionString_ForPostgres_SavesWhichDatabaseItIsFor()
    {
        Controller().SaveConnectionString(new StorageSettingsViewModel
        {
            ConnectionProvider = StorageProvider.Postgres, ConnectionString = ValidPostgresConnectionString
        });

        var settings = _settings.Get();
        settings.ConnectionString.Should().Be(ValidPostgresConnectionString);
        settings.ConnectionProvider.Should().Be(StorageProvider.Postgres);
    }

    [Fact]
    public void SaveConnectionString_SqlServerStringAsPostgres_IsRejected()
    {
        var sut = Controller();

        var result = sut.SaveConnectionString(new StorageSettingsViewModel
        {
            ConnectionProvider = StorageProvider.Postgres, ConnectionString = ValidConnectionString
        });

        sut.ModelState.IsValid.Should().BeFalse();
        ModelOf(result).ConnectionProvider.Should().Be(StorageProvider.Postgres);
        _settings.Get().HasConnectionString.Should().BeFalse();
    }

    [Fact]
    public void SaveConnectionString_ForSqlite_IsRejected()
    {
        var sut = Controller();

        sut.SaveConnectionString(new StorageSettingsViewModel
        {
            ConnectionProvider = StorageProvider.Sqlite, ConnectionString = ValidConnectionString
        });

        sut.ModelState.IsValid.Should().BeFalse();
        _settings.Get().HasConnectionString.Should().BeFalse();
    }

    [Fact]
    public void Index_WithPostgresStringSaved_PreselectsPostgres()
    {
        _settings.SaveConnectionString(StorageProvider.Postgres, ValidPostgresConnectionString);

        var model = ModelOf(Controller().Index());

        model.SavedConnectionProvider.Should().Be(StorageProvider.Postgres);
        model.ConnectionProvider.Should().Be(StorageProvider.Postgres);
    }

    [Fact]
    public async Task TestConnection_WithPostgresString_UsesThePostgresTester()
    {
        _settings.SaveConnectionString(StorageProvider.Postgres, ValidPostgresConnectionString);

        await Controller().TestConnection(CancellationToken.None);

        _postgresTester.Calls.Should().Equal(ValidPostgresConnectionString);
        _tester.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task UseExternal_WithPostgresString_SwitchesToPostgres()
    {
        _settings.SaveConnectionString(StorageProvider.Postgres, ValidPostgresConnectionString);
        var sut = Controller();

        await sut.UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Postgres);
        _tester.Calls.Should().BeEmpty();
        sut.TempData["Success"].Should().BeOfType<string>().Which.Should().StartWith("PostgreSQL will be used");
    }

    [Fact]
    public async Task UseExternal_WithLocalDataAndEmptyPostgres_RefusesAndPointsToPostgresMigration()
    {
        _settings.SaveConnectionString(StorageProvider.Postgres, ValidPostgresConnectionString);
        AddLocalApplication();
        var sut = Controller();

        await sut.UseExternal(CancellationToken.None);

        _settings.Get().Provider.Should().Be(StorageProvider.Sqlite);
        sut.TempData["Warning"].Should().BeOfType<string>().Which.Should().Contain("migrate-to-postgres");
    }
}
