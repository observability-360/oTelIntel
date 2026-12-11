using oTelIntel.Common;
using oTelIntel.Models;

namespace oTelIntel.Data.Migration;

/// <summary>
/// The write side of a one-off copy from local SQLite into an empty external database. Ids are
/// preserved, so every reference between tables stays valid. All tables go in one transaction:
/// either everything is copied or nothing is.
/// </summary>
public interface IStorageMigrator
{
    StorageProvider Target { get; }

    Task<Result<MigrationReport>> MigrateAsync(string targetConnectionString, CancellationToken cancellationToken);
}
