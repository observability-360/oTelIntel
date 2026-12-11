using oTelIntel.Data.Postgres;
using oTelIntel.Data.Sqlite;
using oTelIntel.Data.SqlServer;
using oTelIntel.Models;
using oTelIntel.Security;

namespace oTelIntel.Data;

public static class StorageServiceCollectionExtensions
{
    /// <summary>
    /// Registers the repositories. The application data repositories come from the provider in
    /// <see cref="StorageSelection"/>. Settings and kubeconfigs always stay in SQLite.
    /// </summary>
    public static IServiceCollection AddStorage(this IServiceCollection services, string sqliteConnectionString)
    {
        var cs = sqliteConnectionString;

        // Always local SQLite.
        services.AddSingleton<IStorageSettingsRepository>(sp => TracedRepository<IStorageSettingsRepository>.Wrap(
            new SqliteStorageSettingsRepository(cs, sp.GetRequiredService<ISecretProtector>()), DbSystem.Sqlite));
        services.AddSingleton<IClusterSecretRepository>(sp => TracedRepository<IClusterSecretRepository>.Wrap(
            new SqliteClusterSecretRepository(cs, sp.GetRequiredService<ISecretProtector>()), DbSystem.Sqlite));
        services.AddSingleton(sp => StorageSelection.From(sp.GetRequiredService<IStorageSettingsRepository>().Get()));

        // One tester per external provider.
        services.AddSingleton<IStorageConnectionTester, SqlServerConnectionTester>();
        services.AddSingleton<IStorageConnectionTester, PostgresConnectionTester>();
        services.AddSingleton<StorageConnectionTesters>();

        // Selected per provider.
        services.AddSingleton<IApplicationRepository>(sp => Select<IApplicationRepository>(sp,
            () => new SqliteApplicationRepository(cs), sql => new SqlServerApplicationRepository(sql), pg => new PostgresApplicationRepository(pg)));
        services.AddSingleton<IRepoRepository>(sp => Select<IRepoRepository>(sp,
            () => new SqliteRepoRepository(cs), sql => new SqlServerRepoRepository(sql), pg => new PostgresRepoRepository(pg)));
        services.AddSingleton<IApplicationRepoRepository>(sp => Select<IApplicationRepoRepository>(sp,
            () => new SqliteApplicationRepoRepository(cs), sql => new SqlServerApplicationRepoRepository(sql), pg => new PostgresApplicationRepoRepository(pg)));
        services.AddSingleton<IServiceRepository>(sp => Select<IServiceRepository>(sp,
            () => new SqliteServiceRepository(cs), sql => new SqlServerServiceRepository(sql), pg => new PostgresServiceRepository(pg)));
        services.AddSingleton<IClusterMetadataRepository>(sp => Select<IClusterMetadataRepository>(sp,
            () => new SqliteClusterMetadataRepository(cs), sql => new SqlServerClusterMetadataRepository(sql), pg => new PostgresClusterMetadataRepository(pg)));
        services.AddSingleton<IApplicationClusterRepository>(sp => Select<IApplicationClusterRepository>(sp,
            () => new SqliteApplicationClusterRepository(cs), sql => new SqlServerApplicationClusterRepository(sql), pg => new PostgresApplicationClusterRepository(pg)));
        services.AddSingleton<IVerificationRepository>(sp => Select<IVerificationRepository>(sp,
            () => new SqliteVerificationRepository(cs), sql => new SqlServerVerificationRepository(sql), pg => new PostgresVerificationRepository(pg)));

        // Provider-neutral: cluster metadata from the selected store plus the local kubeconfig.
        services.AddSingleton<IClusterRepository, ClusterRepository>();
        return services;
    }

    private static T Select<T>(IServiceProvider sp, Func<T> sqlite, Func<string, T> sqlServer, Func<string, T> postgres)
        where T : class
    {
        var selection = sp.GetRequiredService<StorageSelection>();
        return selection.Provider switch
        {
            StorageProvider.Sqlite    => TracedRepository<T>.Wrap(sqlite(), DbSystem.Sqlite),
            StorageProvider.SqlServer => TracedRepository<T>.Wrap(sqlServer(selection.ConnectionString!), DbSystem.SqlServer),
            StorageProvider.Postgres  => TracedRepository<T>.Wrap(postgres(selection.ConnectionString!), DbSystem.Postgres),
            _ => throw new InvalidOperationException(
                $"Unknown storage provider {selection.Provider}.")
        };
    }

    /// <summary>OpenTelemetry <c>db.system.name</c> values for the three providers.</summary>
    private static class DbSystem
    {
        public const string Sqlite    = "sqlite";
        public const string SqlServer = "microsoft.sql_server";
        public const string Postgres  = "postgresql";
    }
}
