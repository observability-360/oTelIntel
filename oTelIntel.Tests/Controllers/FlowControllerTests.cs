using Dapper;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using oTelIntel.Controllers;
using oTelIntel.Data;
using oTelIntel.Data.Sqlite;
using oTelIntel.Models;
using oTelIntel.Security;
using oTelIntel.Tests.Data;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.Controllers;

public sealed class FlowControllerTests : IDisposable
{
    private readonly string _connectionString;
    private readonly SqliteConnection _keepAlive;
    private readonly ClusterRepository _clusterRepo;
    private readonly SqliteApplicationClusterRepository _linkRepo;
    private readonly SqliteVerificationRepository _verificationRepo;
    private readonly FlowController _sut;

    public FlowControllerTests()
    {
        _connectionString = $"Data Source=FlowControllerTests_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
        DatabaseInitializer.Initialize(_connectionString);

        _clusterRepo = new ClusterRepository(
            new SqliteClusterMetadataRepository(_connectionString),
            new SqliteClusterSecretRepository(_connectionString, new DataProtectionSecretProtector(new EphemeralDataProtectionProvider())));
        _linkRepo = new SqliteApplicationClusterRepository(_connectionString);
        _verificationRepo = new SqliteVerificationRepository(_connectionString);
        _sut = new FlowController(new SqliteApplicationRepository(_connectionString), _linkRepo, _verificationRepo);
    }

    public void Dispose() => _keepAlive.Dispose();

    private int InsertApplication(string name)
    {
        new SqliteApplicationRepository(_connectionString).Insert(new Application { Name = name });
        return _keepAlive.QuerySingle<int>("SELECT Id FROM Applications WHERE Name = @Name", new { Name = name });
    }

    private (int App, int Cluster) LinkedPair(string app = "App", string cluster = "C")
    {
        var appId = InsertApplication(app);
        var clusterId = _clusterRepo.Insert(new Cluster { Name = cluster });
        _linkRepo.Link(appId, clusterId);
        return (appId, clusterId);
    }

    private FlowViewModel Index(int? applicationId, int? clusterId) =>
        (FlowViewModel)((ViewResult)_sut.Index(applicationId, clusterId)).Model!;

    [Fact]
    public void Index_WithNoSelection_ListsApplicationsAndLoadsNoRun()
    {
        LinkedPair();

        var model = Index(null, null);

        model.State.Should().Be(FlowBoardState.NoSelection);
        model.Applications.Should().ContainSingle(a => a.Name == "App");
        model.Clusters.Should().BeEmpty();
        model.Services.Should().BeEmpty();
    }

    [Fact]
    public void Index_WithApplicationOnly_ListsOnlyItsLinkedClusters()
    {
        var (app, _) = LinkedPair("App", "Linked");
        _clusterRepo.Insert(new Cluster { Name = "Unlinked" });

        var model = Index(app, null);

        model.State.Should().Be(FlowBoardState.NoSelection);
        model.Clusters.Select(c => c.Name).Should().Equal("Linked");
    }

    [Fact]
    public void Index_WithClusterNotLinkedToApplication_ShowsNoRun()
    {
        var (app, _) = LinkedPair();
        var otherCluster = _clusterRepo.Insert(new Cluster { Name = "Other" });
        _verificationRepo.InsertRun(app, otherCluster, DateTime.UtcNow);

        var model = Index(app, otherCluster);

        model.State.Should().Be(FlowBoardState.NoSelection);
        model.SelectedClusterId.Should().BeNull();
    }

    [Fact]
    public void Index_WithUnknownApplication_ShowsNoSelection()
    {
        Index(999, 1).State.Should().Be(FlowBoardState.NoSelection);
    }

    [Fact]
    public void Index_WithLinkedPairNeverVerified_ShowsNotVerified()
    {
        var (app, cluster) = LinkedPair();

        Index(app, cluster).State.Should().Be(FlowBoardState.NotVerified);
    }

    [Fact]
    public void Index_WithVerifiedPair_ShowsLatestRunForThatPairOnly()
    {
        var (appA, cluster) = LinkedPair("AppA", "Shared");
        var appB = InsertApplication("AppB");
        _linkRepo.Link(appB, cluster);

        _verificationRepo.Insert(appA, cluster, Run("a-old", DateTime.UtcNow.AddMinutes(-5)));
        _verificationRepo.Insert(appA, cluster, Run("a-new", DateTime.UtcNow.AddMinutes(-1)));
        _verificationRepo.Insert(appB, cluster, Run("b", DateTime.UtcNow));

        var model = Index(appA, cluster);

        model.State.Should().Be(FlowBoardState.Verified);
        model.Services.Select(s => s.Name).Should().Equal("a-new");
    }

    private static ClusterVerificationResult Run(string serviceName, DateTime scanAt) => new()
    {
        Success = true,
        ScanAt = scanAt,
        Services = [new ServiceVerificationStatus { ServiceName = serviceName, FoundInCluster = true, EmittingTraces = true }]
    };
}
