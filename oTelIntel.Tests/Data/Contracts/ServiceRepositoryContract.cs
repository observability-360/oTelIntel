using FluentAssertions;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data.Contracts;

public abstract class ServiceRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    [SkippableFact]
    public void Insert_ThenGetByRepoId_RoundTripsAllFields()
    {
        var repo = AddRepo();
        var expected = new Service
        {
            RepoId = repo, Name = "api", Path = "src/api", Language = "C#", OtelServiceName = "checkout-api",
            HasTraces = true, HasMetrics = false, HasLogs = true, Include = false
        };

        Db.Services.Insert(expected);

        Db.Services.GetByRepoId(repo).Single()
            .Should().BeEquivalentTo(expected, o => o.Excluding(s => s.Id));
    }

    [SkippableFact]
    public void Insert_WithNullOtelServiceName_RoundTripsNull()
    {
        var repo = AddRepo();

        Db.Services.Insert(new Service { RepoId = repo, Name = "api", OtelServiceName = null });

        Db.Services.GetByRepoId(repo).Single().OtelServiceName.Should().BeNull();
    }

    [SkippableFact]
    public void GetByRepoId_OrdersByNameIgnoringCase_AndOnlyReturnsThatRepo()
    {
        var repo = AddRepo("mine");
        var other = AddRepo("other");
        AddService(repo, "Beta");
        AddService(repo, "alpha");
        AddService(other, "elsewhere");

        Db.Services.GetByRepoId(repo).Select(s => s.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void SetInclude_ChangesOnlyThatService()
    {
        var repo = AddRepo();
        var target = AddService(repo, "target", include: true);
        AddService(repo, "other", include: true);

        Db.Services.SetInclude(target, false);

        Db.Services.GetByRepoId(repo).ToDictionary(s => s.Name, s => s.Include)
            .Should().Equal(new Dictionary<string, bool> { ["target"] = false, ["other"] = true });
    }

    [SkippableFact]
    public void GetByApplicationId_ReturnsServicesOfLinkedReposOnly_OrderedIgnoringCase()
    {
        var app = AddApplication();
        var linked1 = AddRepo("linked1");
        var linked2 = AddRepo("linked2");
        var unlinked = AddRepo("unlinked");
        Db.ApplicationRepos.Link(app, linked1);
        Db.ApplicationRepos.Link(app, linked2);
        AddService(linked1, "Beta");
        AddService(linked2, "alpha");
        AddService(unlinked, "hidden");

        Db.Services.GetByApplicationId(app).Select(s => s.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void DeleteByRepoId_RemovesOnlyThatReposServices()
    {
        var repo = AddRepo("mine");
        var other = AddRepo("other");
        AddService(repo, "gone");
        AddService(other, "kept");

        Db.Services.DeleteByRepoId(repo);

        Db.Services.GetByRepoId(repo).Should().BeEmpty();
        Db.Services.GetByRepoId(other).Select(s => s.Name).Should().Equal("kept");
    }
}
