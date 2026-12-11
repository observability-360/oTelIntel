using FluentAssertions;

namespace oTelIntel.Tests.Data.Contracts;

public abstract class ApplicationClusterRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    [SkippableFact]
    public void GetClustersByApplicationId_ReturnsLinkedClustersOrderedIgnoringCase()
    {
        var app = AddApplication();
        var beta = AddCluster("Beta");
        var alpha = AddCluster("alpha");
        AddCluster("unlinked");
        Db.ApplicationClusters.Link(app, beta);
        Db.ApplicationClusters.Link(app, alpha);

        Db.ApplicationClusters.GetClustersByApplicationId(app).Select(c => c.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void GetClustersByApplicationId_LastVerifiedAtIsLatestRunForThatPairOnly()
    {
        var app = AddApplication("mine");
        var otherApp = AddApplication("other");
        var cluster = AddCluster();
        Db.ApplicationClusters.Link(app, cluster);
        AddRun(app, cluster, SummerUtc);
        AddRun(otherApp, cluster, SummerUtc.AddHours(5)); // later, but a different pair

        var linked = Db.ApplicationClusters.GetClustersByApplicationId(app).Single();

        ShouldBeSameInstant(linked.LastVerifiedAt, SummerUtc);
    }

    [SkippableFact]
    public void GetClustersByApplicationId_NeverIncludesKubeConfig()
    {
        var app = AddApplication();
        Db.ApplicationClusters.Link(app, AddCluster());

        Db.ApplicationClusters.GetClustersByApplicationId(app).Single().KubeConfigContent.Should().BeNull();
    }

    [SkippableFact]
    public void IsLinked_ReflectsLinkAndUnlink()
    {
        var app = AddApplication();
        var cluster = AddCluster();

        Db.ApplicationClusters.IsLinked(app, cluster).Should().BeFalse();
        Db.ApplicationClusters.Link(app, cluster);
        Db.ApplicationClusters.IsLinked(app, cluster).Should().BeTrue();
        Db.ApplicationClusters.Unlink(app, cluster);
        Db.ApplicationClusters.IsLinked(app, cluster).Should().BeFalse();
    }

    [SkippableFact]
    public void Link_WhenAlreadyLinked_IsIgnored()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.ApplicationClusters.Link(app, cluster);

        var act = () => Db.ApplicationClusters.Link(app, cluster);

        act.Should().NotThrow();
        Db.ApplicationClusters.GetClustersByApplicationId(app).Should().ContainSingle();
    }

    [SkippableFact]
    public void Unlink_KeepsVerificationHistory()
    {
        // Runs reference the application and cluster, not the link, so history survives unlinking.
        var app = AddApplication();
        var cluster = AddCluster();
        Db.ApplicationClusters.Link(app, cluster);
        AddRun(app, cluster, SummerUtc);

        Db.ApplicationClusters.Unlink(app, cluster);

        Db.Verifications.CountRuns(app, cluster).Should().Be(1);
    }
}
