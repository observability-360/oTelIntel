using System.ComponentModel.DataAnnotations;
using oTelIntel.Models;

namespace oTelIntel.ViewModels;

public class StorageSettingsViewModel
{
    /// <summary>
    /// A new connection string. Write-only: the saved value is never sent back to the browser, so
    /// leaving this empty keeps whatever is already saved.
    /// </summary>
    [Required(ErrorMessage = "Enter a connection string.")]
    [StringLength(2000, ErrorMessage = "Connection string cannot exceed 2000 characters.")]
    [Display(Name = "Connection string")]
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The external database the new connection string is for. Posted with it; the server rejects
    /// anything but SQL Server or PostgreSQL.
    /// </summary>
    [Required(ErrorMessage = "Choose SQL Server or PostgreSQL.")]
    [Display(Name = "Database")]
    public StorageProvider? ConnectionProvider { get; set; }

    // Display only. Always set on the server; the controller never reads them from a post.
    public StorageProvider ActiveProvider { get; set; }
    public StorageProvider SavedProvider { get; set; }
    public bool HasConnectionString { get; set; }
    public StorageProvider? SavedConnectionProvider { get; set; }

    /// <summary>A switch is saved but the app has not restarted yet.</summary>
    public bool RestartPending => SavedProvider != ActiveProvider;

    /// <summary>Settings can only change while running on SQLite with no switch pending.</summary>
    public bool CanEditConnection => ActiveProvider == StorageProvider.Sqlite && SavedProvider == StorageProvider.Sqlite;

    /// <summary>The external databases a connection string can be saved for, in display order.</summary>
    public static readonly IReadOnlyList<StorageProvider> ExternalProviders = [StorageProvider.SqlServer, StorageProvider.Postgres];

    public static string Label(StorageProvider provider) => provider.DisplayName();

    /// <summary>The DBA scripts the database needs, shown next to the connection string.</summary>
    public static string SchemaScripts(StorageProvider provider) => provider == StorageProvider.Postgres
        ? "db/postgres/001_app_schema.sql"
        : "db/sqlserver/002_app_schema.sql and 003_verification_details.sql";
}
