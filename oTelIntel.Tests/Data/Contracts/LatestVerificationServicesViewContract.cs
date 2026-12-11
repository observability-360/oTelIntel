using FluentAssertions;
using oTelIntel.Models;
using oTelIntel.Tests.Data;

namespace oTelIntel.Tests.Data.Contracts;

/// <summary>The LatestVerificationServices reporting view: one row per service of each pair's latest run.</summary>
public abstract class LatestVerificationServicesViewContract(StoreProvider provider) : StoreContract(provider)
{
    public sealed class Row
    {
        public int VerificationId { get; set; }
        public int VerificationServiceId { get; set; }
        public string ApplicationName { get; set; } = string.Empty;
        public string ClusterName { get; set; } = string.Empty;
        public bool Success { get; set; }
        public int Seq { get; set; }
        public string ServiceName { get; set; } = string.Empty;
        public string? OtelServiceName { get; set; }
        public bool FoundInCluster { get; set; }
        public bool? EmittingTraces { get; set; }
        public bool? EmittingMetrics { get; set; }
        public bool? EmittingLogs { get; set; }
        public bool TracesOk { get; set; }
        public bool MetricsOk { get; set; }
        public bool LogsOk { get; set; }
        public bool AllOk { get; set; }
        public int IssueCount { get; set; }
    }

    private IReadOnlyList<Row> View() =>
        Query<Row>("SELECT * FROM LatestVerificationServices ORDER BY ApplicationName, ClusterName, Seq");

    private static ClusterVerificationResult RunWithServices(DateTime at, params string[] names) => new()
    {
        ScanAt = at,
        Services = names.Select(n => new ServiceVerificationStatus { ServiceName = n }).ToList()
    };

    [SkippableFact]
    public void View_ReturnsServicesOfTheLatestRunOnly_InRunOrder()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, RunWithServices(SummerUtc.AddHours(-1), "old"));
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        View().Select(r => (r.Seq, r.ServiceName)).Should().Equal((0, "api"), (1, "api"), (2, "worker"));
    }

    [SkippableFact]
    public void View_UsesTheSameRunAsLatestVerifications()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, RunWithServices(SummerUtc, "first"));
        var latest = Db.Verifications.Insert(app, cluster, RunWithServices(SummerUtc, "second"));

        View().Should().ContainSingle().Which.VerificationId.Should().Be(latest);
    }

    [SkippableFact]
    public void View_ReturnsServicesForEveryPair_WithNames()
    {
        var app = AddApplication("Payments");
        var prod = AddCluster("prod");
        var test = AddCluster("test");
        Db.Verifications.Insert(app, prod, RunWithServices(SummerUtc, "api"));
        Db.Verifications.Insert(app, test, RunWithServices(SummerUtc, "worker"));

        View().Select(r => (r.ApplicationName, r.ClusterName, r.ServiceName))
            .Should().Equal(("Payments", "prod", "api"), ("Payments", "test", "worker"));
    }

    [SkippableFact]
    public void View_ReturnsServiceColumns_KeepingUncheckedEmissionAsNull()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        var api = View().First();
        (api.OtelServiceName, api.FoundInCluster, api.EmittingTraces, api.EmittingMetrics, api.EmittingLogs)
            .Should().Be(("checkout-api", true, true, false, (bool?)null));
    }

    [SkippableFact]
    public void View_CountsIssuesPerService()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        View().Select(r => r.IssueCount).Should().Equal(2, 1, 0);
    }

    [SkippableFact]
    public void View_VerificationServiceId_JoinsToTheServicesIssues()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));
        var first = View().First();

        Query<string>(
                $"SELECT Message FROM VerificationServiceIssues WHERE VerificationServiceId = {first.VerificationServiceId} ORDER BY Seq")
            .Should().Equal("No metrics", "Endpoint uses ☕");
    }

    [SkippableTheory]
    [InlineData(true,  true,  true)]   // expected and emitting
    [InlineData(false, true,  true)]   // emitting although not expected
    [InlineData(false, false, true)]   // not expected, not emitting
    [InlineData(true,  false, false)]  // expected but silent
    [InlineData(true,  null,  false)]  // not checked
    [InlineData(false, null,  false)]  // not checked
    public void View_LogsOk_FollowsHasAndEmittingLogs(bool hasLogs, bool? emittingLogs, bool expected)
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, new ClusterVerificationResult
        {
            ScanAt = SummerUtc,
            Services = [new ServiceVerificationStatus { ServiceName = "api", HasLogs = hasLogs, EmittingLogs = emittingLogs }]
        });

        View().Should().ContainSingle().Which.LogsOk.Should().Be(expected);
    }

    [SkippableFact]
    public void View_TracesOkAndMetricsOk_UseTheirOwnSignal()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, new ClusterVerificationResult
        {
            ScanAt = SummerUtc,
            Services =
            [
                new ServiceVerificationStatus
                {
                    ServiceName = "api",
                    HasTraces = true, EmittingTraces = true,
                    HasMetrics = true, EmittingMetrics = false,
                    HasLogs = true, EmittingLogs = false
                }
            ]
        });

        var api = View().Single();
        (api.TracesOk, api.MetricsOk, api.LogsOk).Should().Be((true, false, false));
    }

    [SkippableTheory]
    [InlineData(true,  true,  true,  true)]   // all emitting
    [InlineData(false, true,  true,  false)]  // traces expected but silent
    [InlineData(true,  false, true,  false)]  // metrics expected but silent
    [InlineData(true,  true,  false, false)]  // logs expected but silent
    public void View_AllOk_RequiresEverySignalOk(bool tracesEmitting, bool metricsEmitting, bool logsEmitting, bool expected)
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, new ClusterVerificationResult
        {
            ScanAt = SummerUtc,
            Services =
            [
                new ServiceVerificationStatus
                {
                    ServiceName = "api",
                    HasTraces = true, EmittingTraces = tracesEmitting,
                    HasMetrics = true, EmittingMetrics = metricsEmitting,
                    HasLogs = true, EmittingLogs = logsEmitting
                }
            ]
        });

        View().Single().AllOk.Should().Be(expected);
    }

    [SkippableFact]
    public void View_AllOk_IsFalse_WhenASignalWasNotChecked()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.Verifications.Insert(app, cluster, new ClusterVerificationResult
        {
            ScanAt = SummerUtc,
            Services =
            [
                new ServiceVerificationStatus
                {
                    ServiceName = "api",
                    HasTraces = true, EmittingTraces = true,
                    HasMetrics = true, EmittingMetrics = true,
                    HasLogs = false, EmittingLogs = null
                }
            ]
        });

        View().Single().AllOk.Should().BeFalse();
    }

    [SkippableFact]
    public void View_RunWithNoServices_HasNoRows()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        AddRun(app, cluster, SummerUtc);

        View().Should().BeEmpty();
    }
}
