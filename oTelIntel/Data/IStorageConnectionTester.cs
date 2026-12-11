using oTelIntel.Common;
using oTelIntel.Models;

namespace oTelIntel.Data;

/// <param name="HasData">True when Applications, Repos or Clusters already contain rows.</param>
public record StorageDatabaseState(bool HasData);

/// <summary>Checks that an external database is usable as the application data store.</summary>
public interface IStorageConnectionTester
{
    StorageProvider Provider { get; }

    /// <summary>
    /// Connects, checks every application table from the provider's db scripts exists and is
    /// readable, and reports whether it already holds data. Failure messages are safe to show to a user.
    /// </summary>
    Task<Result<StorageDatabaseState>> CheckAsync(string connectionString, CancellationToken cancellationToken);
}

/// <summary>
/// The registered testers, looked up by provider. Lets callers pick the tester for a provider
/// chosen at run time without resolving it from the service provider themselves.
/// </summary>
public sealed class StorageConnectionTesters(IEnumerable<IStorageConnectionTester> testers)
{
    private readonly IReadOnlyDictionary<StorageProvider, IStorageConnectionTester> _byProvider =
        testers.ToDictionary(t => t.Provider);

    /// <summary>The tester for an external provider. A missing one is a registration bug, not a user error.</summary>
    public IStorageConnectionTester For(StorageProvider provider) =>
        _byProvider.TryGetValue(provider, out var tester)
            ? tester
            : throw new InvalidOperationException($"No connection tester is registered for {provider}.");
}
