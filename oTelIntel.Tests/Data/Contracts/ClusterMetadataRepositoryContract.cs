using FluentAssertions;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data.Contracts;

public abstract class ClusterMetadataRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    private static Cluster Sample(string name = "prod") => new()
    {
        Name = name, UseInClusterConfig = true, Namespace = "observability",
        CollectorServiceName = "otel-collector", CountConnectorPort = 9999,
        CountConnectorScrapeAttempts = 4, CountConnectorScrapeDelaySeconds = 7
    };

    [SkippableFact]
    public void Insert_ReturnsId_AndGetByIdRoundTripsAllFields()
    {
        var id = Db.Clusters.Insert(Sample());

        Db.Clusters.GetById(id).Should().BeEquivalentTo(Sample(), o => o
            .Excluding(c => c.Id).Excluding(c => c.LastVerifiedAt));
    }

    [SkippableFact]
    public void Insert_NeverStoresKubeConfig()
    {
        var cluster = Sample();
        cluster.KubeConfigContent = "apiVersion: v1";

        var id = Db.Clusters.Insert(cluster);

        Db.Clusters.GetById(id)!.KubeConfigContent.Should().BeNull();
    }

    [SkippableFact]
    public void GetById_WhenMissing_ReturnsNull()
    {
        Db.Clusters.GetById(int.MaxValue).Should().BeNull();
    }

    [SkippableFact]
    public void Update_ChangesAllFields()
    {
        var id = AddCluster("old");
        var updated = Sample("new");
        updated.Id = id;

        Db.Clusters.Update(updated);

        Db.Clusters.GetById(id).Should().BeEquivalentTo(updated, o => o.Excluding(c => c.LastVerifiedAt));
    }

    [SkippableFact]
    public void GetAll_OrdersByNameIgnoringCase()
    {
        AddCluster("Beta");
        AddCluster("alpha");

        Db.Clusters.GetAll().Select(c => c.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void LastVerifiedAt_IsNullBeforeAnyRun()
    {
        Db.Clusters.GetById(AddCluster())!.LastVerifiedAt.Should().BeNull();
    }

    [SkippableFact]
    public void LastVerifiedAt_IsLatestRunForAnyApplication()
    {
        var cluster = AddCluster();
        var app1 = AddApplication("one");
        var app2 = AddApplication("two");
        AddRun(app1, cluster, SummerUtc);
        AddRun(app2, cluster, SummerUtc.AddHours(3));
        AddRun(app1, cluster, SummerUtc.AddHours(1));

        ShouldBeSameInstant(Db.Clusters.GetById(cluster)!.LastVerifiedAt, SummerUtc.AddHours(3));
        ShouldBeSameInstant(Db.Clusters.GetAll().Single().LastVerifiedAt, SummerUtc.AddHours(3));
    }

    [SkippableFact]
    public void Delete_RemovesClusterWithItsLinksAndRuns()
    {
        var app = AddApplication();
        var cluster = AddCluster();
        Db.ApplicationClusters.Link(app, cluster);
        AddRun(app, cluster, SummerUtc);

        Db.Clusters.Delete(cluster);

        Db.Clusters.GetById(cluster).Should().BeNull();
        Db.ApplicationClusters.IsLinked(app, cluster).Should().BeFalse();
        Db.Verifications.CountRuns(app, cluster).Should().Be(0);
    }
}
