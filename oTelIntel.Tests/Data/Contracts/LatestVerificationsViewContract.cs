using FluentAssertions;
using oTelIntel.Models;
using oTelIntel.Tests.Data;

namespace oTelIntel.Tests.Data.Contracts;

/// <summary>The LatestVerifications reporting view, which third-party tools read directly.</summary>
public abstract class LatestVerificationsViewContract(StoreProvider provider) : StoreContract(provider)
{
    public sealed class Row
    {
        public int VerificationId { get; set; }
        public int ApplicationId { get; set; }
        public string ApplicationName { get; set; } = string.Empty;
        public int ClusterId { get; set; }
        public string ClusterName { get; set; } = string.Empty;
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public bool CollectorReachable { get; set; }
        public string CollectorLogScan { get; set; } = string.Empty;
        public int ServiceCount { get; set; }
        public int ServicesFoundInCluster { get; set; }
        public int ServicesEmittingTraces { get; set; }
        public int ServicesEmittingMetrics { get; set; }
        public int ServicesEmittingLogs { get; set; }
    }

    private IReadOnlyList<Row> View() =>
        Query<Row>("SELECT * FROM LatestVerifications ORDER BY ApplicationName, ClusterName");

    private int Run(int app, int cluster, DateTime at, string marker) =>
        Db.Verifications.Insert(app, cluster, new ClusterVerificationResult { ScanAt = at, ErrorMessage = marker });

    [SkippableFact]
    public void View_ReturnsOneRowPerPair_WithTheNewestRun()
    {
        var app = AddApplication("Payments");
        var prod = AddCluster("prod");
        var test = AddCluster("test");
        Run(app, prod, SummerUtc.AddHours(2), "prod-newest");
        Run(app, prod, SummerUtc, "prod-older");
        Run(app, test, SummerUtc, "test-only");

        View().Select(r => (r.ApplicationName, r.ClusterName, r.ErrorMessage))
            .Should().Equal(("Payments", "prod", "prod-newest"), ("Payments", "test", "test-only"));
    }

    [SkippableFact]
    public void View_WhenTwoRunsShareATime_ReturnsTheLaterInserted()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Run(app, cluster, SummerUtc, "first");
        var second = Run(app, cluster, SummerUtc, "second");

        View().Should().ContainSingle().Which.VerificationId.Should().Be(second);
    }

    [SkippableFact]
    public void View_AgreesWithTheRepositorysLatestRun()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Run(app, cluster, SummerUtc, "a");
        Run(app, cluster, SummerUtc.AddMinutes(-5), "b");

        View().Single().VerificationId.Should().Be(Db.Verifications.GetLatest(app, cluster)!.Id);
    }

    [SkippableFact]
    public void View_ReturnsRunAndCollectorColumns()
    {
        var app = AddApplication("Payments");
        var cluster = AddCluster("prod");
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        var row = View().Single();
        row.ApplicationId.Should().Be(app);
        row.ClusterId.Should().Be(cluster);
        row.Success.Should().BeFalse();
        row.CollectorReachable.Should().BeTrue();
        row.CollectorLogScan.Should().Be("AccessDenied");
    }

    [SkippableFact]
    public void View_CountsServicesOfTheLatestRun()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        // Full: 3 services, 1 found in cluster, traces true, metrics false, logs not checked (null).
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        var row = View().Single();
        (row.ServiceCount, row.ServicesFoundInCluster, row.ServicesEmittingTraces,
                row.ServicesEmittingMetrics, row.ServicesEmittingLogs)
            .Should().Be((3, 1, 1, 0, 0));
    }

    [SkippableFact]
    public void View_RunWithNoServices_HasZeroCounts()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        AddRun(app, cluster, SummerUtc);

        var row = View().Single();
        (row.ServiceCount, row.ServicesFoundInCluster, row.ServicesEmittingTraces)
            .Should().Be((0, 0, 0));
    }

    [SkippableFact]
    public void View_OmitsPairsWithNoRuns()
    {
        AddApplication();
        AddCluster();

        View().Should().BeEmpty();
    }
}
