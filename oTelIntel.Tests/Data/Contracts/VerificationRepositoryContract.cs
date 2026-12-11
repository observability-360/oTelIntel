using FluentAssertions;
using oTelIntel.Tests.Data;

namespace oTelIntel.Tests.Data.Contracts;

public abstract class VerificationRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    private (int App, int Cluster) Pair(string app = "App", string cluster = "cluster") =>
        (AddApplication(app), AddCluster(cluster));

    private static readonly string[] DetailTables =
        ["VerificationServices", "VerificationServiceIssues", "VerificationCollectorItems"];

    [SkippableFact]
    public void Insert_ThenGetLatest_RoundTripsRunFields()
    {
        var (app, cluster) = Pair();

        var id = Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        var latest = Db.Verifications.GetLatest(app, cluster)!;
        latest.Id.Should().Be(id);
        latest.ApplicationId.Should().Be(app);
        latest.ClusterId.Should().Be(cluster);
        latest.Success.Should().BeFalse();
        ShouldBeSameInstant(latest.VerifiedAt, SummerUtc);
    }

    [SkippableFact]
    public void Insert_ThenGetLatest_RoundTripsEveryDetail_InOrder()
    {
        var (app, cluster) = Pair();
        var expected = VerificationRuns.Full(SummerUtc);

        Db.Verifications.Insert(app, cluster, expected);

        Db.Verifications.GetLatest(app, cluster)!.Result
            .Should().BeEquivalentTo(expected, o => AtStorePrecision(o).WithStrictOrdering());
    }

    [SkippableFact]
    public void GetLatest_ReturnsDetailDatesAsUtc()
    {
        var (app, cluster) = Pair();
        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        var result = Db.Verifications.GetLatest(app, cluster)!.Result;

        result.ScanAt.Kind.Should().Be(DateTimeKind.Utc);
        result.Services[0].TracesConfirmedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [SkippableFact]
    public void Insert_ThenGetLatest_RoundTripsEmptyRun()
    {
        var (app, cluster) = Pair();
        var expected = VerificationRuns.Empty(SummerUtc);

        Db.Verifications.Insert(app, cluster, expected);

        Db.Verifications.GetLatest(app, cluster)!.Result.Should().BeEquivalentTo(expected, AtStorePrecision);
    }

    [SkippableFact]
    public void Insert_StoresOneRowPerServiceIssueAndCollectorItem()
    {
        var (app, cluster) = Pair();

        Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc));

        DetailTables.Select(CountRows).Should().Equal(3, 3, 5);
    }

    [SkippableFact]
    public void Insert_BeyondRetention_DeletesDetailsOfPrunedRuns()
    {
        var (app, cluster) = Pair();

        for (var i = 0; i < StoreProvider.RunsToKeepPerPair + 2; i++)
            Db.Verifications.Insert(app, cluster, VerificationRuns.Full(SummerUtc.AddHours(i)));

        DetailTables.Select(CountRows).Should().Equal(
            3 * StoreProvider.RunsToKeepPerPair, 3 * StoreProvider.RunsToKeepPerPair, 5 * StoreProvider.RunsToKeepPerPair);
    }

    [SkippableFact]
    public void GetLatest_WithNoRuns_ReturnsNull()
    {
        var (app, cluster) = Pair();

        Db.Verifications.GetLatest(app, cluster).Should().BeNull();
    }

    [SkippableFact]
    public void GetLatest_ReturnsMostRecentByVerifiedAt_NotByInsertOrder()
    {
        var (app, cluster) = Pair();
        var newest = AddRun(app, cluster, SummerUtc.AddHours(2));
        AddRun(app, cluster, SummerUtc);

        Db.Verifications.GetLatest(app, cluster)!.Id.Should().Be(newest);
    }

    [SkippableFact]
    public void Insert_BeyondRetention_PrunesOldestRunsOfThatPairOnly()
    {
        var (app, cluster) = Pair();
        var otherApp = AddApplication("other");
        AddRun(otherApp, cluster, SummerUtc.AddDays(-1));

        for (var i = 0; i < StoreProvider.RunsToKeepPerPair + 2; i++)
            AddRun(app, cluster, SummerUtc.AddHours(i));

        Db.Verifications.CountRuns(app, cluster).Should().Be(StoreProvider.RunsToKeepPerPair);
        Db.Verifications.CountRuns(otherApp, cluster).Should().Be(1);
        ShouldBeSameInstant(Db.Verifications.GetLatest(app, cluster)!.VerifiedAt,
            SummerUtc.AddHours(StoreProvider.RunsToKeepPerPair + 1));
    }

    [SkippableFact]
    public void GetRecentLatestPerPair_ReturnsLatestRunOfEachPair_MostRecentFirst_WithNames()
    {
        var app = AddApplication("Payments");
        var prod = AddCluster("prod");
        var test = AddCluster("test");
        AddRun(app, prod, SummerUtc);
        AddRun(app, prod, SummerUtc.AddHours(4), success: false);
        AddRun(app, test, SummerUtc.AddHours(2));

        var recent = Db.Verifications.GetRecentLatestPerPair(10);

        recent.Select(r => (r.ApplicationName, r.ClusterName, r.Success))
            .Should().Equal(("Payments", "prod", false), ("Payments", "test", true));
        ShouldBeSameInstant(recent[0].VerifiedAt, SummerUtc.AddHours(4));
    }

    [SkippableFact]
    public void GetRecentLatestPerPair_HonoursLimit()
    {
        var app = AddApplication();
        AddRun(app, AddCluster("a"), SummerUtc);
        AddRun(app, AddCluster("b"), SummerUtc.AddHours(1));
        AddRun(app, AddCluster("c"), SummerUtc.AddHours(2));

        Db.Verifications.GetRecentLatestPerPair(2).Select(r => r.ClusterName).Should().Equal("c", "b");
    }

    [SkippableFact]
    public void CountVerifiedClusters_CountsDistinctClustersWithAnyRun()
    {
        var app1 = AddApplication("one");
        var app2 = AddApplication("two");
        var verified = AddCluster("verified");
        AddCluster("never");
        AddRun(app1, verified, SummerUtc);
        AddRun(app2, verified, SummerUtc);

        Db.Verifications.CountVerifiedClusters().Should().Be(1);
    }
}
