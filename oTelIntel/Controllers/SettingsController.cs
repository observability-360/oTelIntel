using Microsoft.AspNetCore.Mvc;
using oTelIntel.Data;
using oTelIntel.Data.Migration;
using oTelIntel.Models;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

/// <summary>
/// Storage settings. Switching to an external database (SQL Server or PostgreSQL) is one-way and
/// takes effect after a restart: the running process keeps the provider it started with
/// (<see cref="StorageSelection"/>).
/// </summary>
public class SettingsController(
    IStorageSettingsRepository settingsRepository,
    StorageSelection active,
    StorageConnectionTesters testers,
    IApplicationRepository applicationRepository,
    IRepoRepository repoRepository,
    IClusterRepository clusterRepository) : Controller
{
    [HttpGet]
    public IActionResult Index() => View(BuildModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult SaveConnectionString(StorageSettingsViewModel model)
    {
        var current = BuildModel();
        if (!current.CanEditConnection)
        {
            TempData["Warning"] = "The connection string can only be changed while running on SQLite with no switch pending.";
            return RedirectToAction(nameof(Index));
        }

        var connectionString = model.ConnectionString?.Trim();
        IReadOnlyList<string> warnings = [];
        if (ModelState.IsValid)
        {
            var check = ConnectionStringValidator.Check(model.ConnectionProvider!.Value, connectionString!);
            if (!check.IsValid)
                ModelState.AddModelError(nameof(model.ConnectionString), check.Error!);
            warnings = check.Warnings;
        }

        if (!ModelState.IsValid)
        {
            current.ConnectionProvider = model.ConnectionProvider; // the choice, never the rejected value
            return View(nameof(Index), current);
        }

        settingsRepository.SaveConnectionString(model.ConnectionProvider!.Value, connectionString);
        TempData["Success"] = "Connection string saved. Test it before switching.";
        if (warnings.Count > 0)
            TempData["Warning"] = string.Join(" ", warnings);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TestConnection(CancellationToken cancellationToken)
    {
        var settings = settingsRepository.Get();
        if (!settings.HasConnectionString)
        {
            TempData["Warning"] = "Save a connection string before testing it.";
            return RedirectToAction(nameof(Index));
        }

        var result = await testers.For(settings.ConnectionProvider!.Value).CheckAsync(settings.ConnectionString!, cancellationToken);
        if (result.IsSuccess)
            TempData["Success"] = result.Value!.HasData
                ? "Connected. All tables found, and the database already contains data."
                : "Connected. All tables found, and the database is empty.";
        else
            TempData["Warning"] = $"Connection test failed. {result.Error!.Message}";

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Switches, from the next start, to the external database the saved connection string is for.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UseExternal(CancellationToken cancellationToken)
    {
        var settings = settingsRepository.Get();
        if (active.IsExternal || settings.Provider != StorageProvider.Sqlite)
            return RedirectToAction(nameof(Index));

        if (!settings.HasConnectionString)
        {
            TempData["Warning"] = "Save and test a connection string before switching.";
            return RedirectToAction(nameof(Index));
        }

        var target = settings.ConnectionProvider!.Value;
        var result = await testers.For(target).CheckAsync(settings.ConnectionString!, cancellationToken);
        if (!result.IsSuccess)
        {
            TempData["Warning"] = $"Not switched. {result.Error!.Message}";
            return RedirectToAction(nameof(Index));
        }

        // Switching to an empty database while local data exists would hide that data, and the
        // kubeconfigs it relies on would no longer line up with any cluster.
        if (!result.Value!.HasData && LocalDataExists())
        {
            TempData["Warning"] =
                $"Not switched. This installation has data in SQLite but the {StorageSettingsViewModel.Label(target)} database is empty. " +
                $"Copy the data across first with the {MigrateCommand.Verb(target)} command.";
            return RedirectToAction(nameof(Index));
        }

        settingsRepository.SetProvider(target);
        TempData["Success"] = $"{StorageSettingsViewModel.Label(target)} will be used after the app restarts. Until then it keeps running on SQLite.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Cancels a switch that has not taken effect yet.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult CancelSwitch()
    {
        if (!active.IsExternal)
        {
            settingsRepository.SetProvider(StorageProvider.Sqlite);
            TempData["Success"] = "Switch cancelled. The app stays on SQLite.";
        }
        return RedirectToAction(nameof(Index));
    }

    private bool LocalDataExists() =>
        applicationRepository.GetAll().Any() || repoRepository.GetAll().Any() || clusterRepository.GetAll().Any();

    private StorageSettingsViewModel BuildModel()
    {
        var settings = settingsRepository.Get();
        return new StorageSettingsViewModel
        {
            ActiveProvider          = active.Provider,
            SavedProvider           = settings.Provider,
            HasConnectionString     = settings.HasConnectionString,
            SavedConnectionProvider = settings.ConnectionProvider,
            ConnectionProvider      = settings.ConnectionProvider ?? StorageProvider.SqlServer
        };
    }
}
