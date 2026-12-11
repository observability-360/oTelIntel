using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Services;

namespace oTelIntel.Tests.Services;

public class RepoAnalysisServiceLockTests
{
    /// <summary>
    /// Test double that replaces git clone/scan with a controllable async gate.
    /// SqliteServiceRepository is constructed but never called by the override.
    /// </summary>
    private sealed class ControlledRepoAnalysisService()
        : RepoAnalysisService(Path.GetTempPath(), new SqliteServiceRepository("Data Source=:memory:"),
            NullLogger<RepoAnalysisService>.Instance)
    {
        private readonly SemaphoreSlim _gate = new(0);
        private readonly ConcurrentDictionary<int, TaskCompletionSource> _entered = new();
        private int _activeCount;
        private int _maxActiveCount;

        public int MaxConcurrentCount => _maxActiveCount;

        public Task WhenEntered(int repoId) =>
            _entered.GetOrAdd(repoId, _ => new TaskCompletionSource()).Task;

        public void Release(int count = 1) => _gate.Release(count);

        protected override async Task<AnalysisResult> ExecuteCoreAsync(
            int repoId, string repoUrl, string? sourcePath, CancellationToken cancellationToken)
        {
            int active = Interlocked.Increment(ref _activeCount);
            InterlockedMax(ref _maxActiveCount, active);

            _entered.GetOrAdd(repoId, _ => new TaskCompletionSource()).TrySetResult();

            await _gate.WaitAsync(cancellationToken);

            Interlocked.Decrement(ref _activeCount);
            return new AnalysisResult(true, 0);
        }

        private static void InterlockedMax(ref int location, int candidate)
        {
            int snapshot;
            do { snapshot = location; }
            while (snapshot < candidate
                && Interlocked.CompareExchange(ref location, candidate, snapshot) != snapshot);
        }
    }

    // -----------------------------------------------------------------------
    // Same repo ID — must serialise
    // -----------------------------------------------------------------------

    [Fact]
    public async Task AnalyseAsync_SameRepoId_RunsSequentially()
    {
        var sut = new ControlledRepoAnalysisService();

        // Start first analysis; wait until it is inside ExecuteCoreAsync so the
        // semaphore is definitely held before starting the second call.
        var task1 = sut.AnalyseAsync(1, "https://example.com/repo");
        await sut.WhenEntered(1);

        var task2 = sut.AnalyseAsync(1, "https://example.com/repo");

        sut.Release();   // unblock task1
        await task1;

        sut.Release();   // unblock task2 (which is now holding the semaphore)
        await task2;

        sut.MaxConcurrentCount.Should().Be(1,
            because: "analyses for the same repo must not overlap");
    }

    // -----------------------------------------------------------------------
    // Different repo IDs — must not block each other
    // -----------------------------------------------------------------------

    [Fact]
    public async Task AnalyseAsync_DifferentRepoIds_BothEnterConcurrently()
    {
        var sut = new ControlledRepoAnalysisService();

        var task1 = sut.AnalyseAsync(1, "https://example.com/repo1");
        var task2 = sut.AnalyseAsync(2, "https://example.com/repo2");

        // Both tasks must enter ExecuteCoreAsync before either completes.
        // If the lock were incorrectly global this would deadlock — the timeout
        // converts a hang into a test failure.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var bothEntered = Task.WhenAll(sut.WhenEntered(1), sut.WhenEntered(2));
        await bothEntered.WaitAsync(cts.Token);

        sut.MaxConcurrentCount.Should().BeGreaterThanOrEqualTo(2,
            because: "different repos must be analysable concurrently");

        sut.Release(2);
        await Task.WhenAll(task1, task2);
    }
}
