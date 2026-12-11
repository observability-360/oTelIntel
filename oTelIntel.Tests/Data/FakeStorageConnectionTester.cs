using oTelIntel.Common;
using oTelIntel.Data;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data;

/// <summary>Returns a preset result and records calls. Hand-rolled because the suite does not use Moq.</summary>
internal sealed class FakeStorageConnectionTester(StorageProvider provider = StorageProvider.SqlServer) : IStorageConnectionTester
{
    public StorageProvider Provider => provider;

    public Result<StorageDatabaseState> Result { get; set; } =
        Result<StorageDatabaseState>.Success(new StorageDatabaseState(HasData: false));

    public List<string> Calls { get; } = [];

    public Task<Result<StorageDatabaseState>> CheckAsync(string connectionString, CancellationToken cancellationToken)
    {
        Calls.Add(connectionString);
        return Task.FromResult(Result);
    }

    public static Result<StorageDatabaseState> Failing(string message) =>
        Result<StorageDatabaseState>.Failure(new Error(ErrorCode.DatabaseUnavailable, message));
}
