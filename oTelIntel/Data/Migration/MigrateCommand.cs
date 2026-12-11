using oTelIntel.Models;

namespace oTelIntel.Data.Migration;

/// <summary>
/// <c>dotnet oTelIntel.dll migrate-to-sqlserver</c> and <c>migrate-to-postgres</c>: copies the local
/// application data into the external database saved on the Settings page. The connection string
/// is read from the encrypted settings, never from the command line, so it does not end up in shell
/// history.
/// </summary>
public sealed class MigrateCommand(
    IStorageSettingsRepository settingsRepository,
    IStorageConnectionTester tester,
    IStorageMigrator migrator,
    TextWriter output)
{
    public const int Success = 0;
    public const int Failure = 1;

    /// <summary>The command-line verb for each target, also named in the Settings page's refusal.</summary>
    public static string Verb(StorageProvider target) =>
        target == StorageProvider.Postgres ? "migrate-to-postgres" : "migrate-to-sqlserver";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var target = migrator.Target;
        var label = target.DisplayName();
        var settings = settingsRepository.Get();

        if (settings.Provider != StorageProvider.Sqlite)
            return Fail($"Storage is already set to {settings.Provider}, so local SQLite may be out of date. Nothing was copied.");

        if (!settings.HasConnectionString)
            return Fail($"No {label} connection string is saved. Save one on the Settings page first.");

        // The tester would reject another database's string too, but with a misleading connection error.
        if (settings.ConnectionProvider != target)
            return Fail($"The saved connection string is for {settings.ConnectionProvider}, not {label}. Nothing was copied.");

        output.WriteLine($"Checking the {label} database...");
        var check = await tester.CheckAsync(settings.ConnectionString!, cancellationToken);
        if (!check.IsSuccess)
            return Fail(check.Error!.Message);

        output.WriteLine("Copying application data from local SQLite...");
        var result = await migrator.MigrateAsync(settings.ConnectionString!, cancellationToken);
        if (!result.IsSuccess)
            return Fail(result.Error!.Message);

        foreach (var table in result.Value!.Tables)
            output.WriteLine(table.Skipped == 0
                ? $"  {table.Table,-26} {table.Copied,6} copied"
                : $"  {table.Table,-26} {table.Copied,6} copied, {table.Skipped} skipped (their parent row no longer exists)");

        output.WriteLine();
        output.WriteLine("Done. Kubeconfigs stay in local SQLite and were not copied.");
        output.WriteLine($"Next: open Settings, choose 'Use {label} after restart', then restart the app.");
        return Success;
    }

    private int Fail(string message)
    {
        output.WriteLine($"Migration not run: {message}");
        return Failure;
    }
}
