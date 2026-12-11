using FluentAssertions;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data.Contracts;

public abstract class RepoRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    [SkippableFact]
    public void Insert_ReturnsId_AndGetByIdRoundTrips()
    {
        var id = Db.Repos.Insert(new Repo { Name = "checkout", Url = "https://example.com/checkout.git" });

        Db.Repos.GetById(id).Should().BeEquivalentTo(new Repo
        {
            Id = id, Name = "checkout", Url = "https://example.com/checkout.git", LastAnalysedAt = null
        });
    }

    [SkippableFact]
    public void Insert_WithSourcePath_RoundTripsIt()
    {
        var id = Db.Repos.Insert(new Repo { Name = "monorepo", Url = "https://example.com/mono.git", SourcePath = "src/services" });

        Db.Repos.GetById(id)!.SourcePath.Should().Be("src/services");
        Db.Repos.GetAll().Single(r => r.Id == id).SourcePath.Should().Be("src/services");
    }

    [SkippableFact]
    public void Update_SetsAndClearsSourcePath()
    {
        var id = AddRepo();

        Db.Repos.Update(new Repo { Id = id, Name = "repo", Url = "https://example.com/r.git", SourcePath = "src" });
        Db.Repos.GetById(id)!.SourcePath.Should().Be("src");

        Db.Repos.Update(new Repo { Id = id, Name = "repo", Url = "https://example.com/r.git", SourcePath = null });
        Db.Repos.GetById(id)!.SourcePath.Should().BeNull();
    }

    [SkippableFact]
    public void GetRecentlyAnalysed_IncludesSourcePath()
    {
        var id = Db.Repos.Insert(new Repo { Name = "monorepo", Url = "https://example.com/mono.git", SourcePath = "src" });
        Db.Repos.SetLastAnalysedAt(id, SummerUtc);

        Db.Repos.GetRecentlyAnalysed(1).Single().SourcePath.Should().Be("src");
    }

    [SkippableFact]
    public void Insert_Twice_ReturnsDistinctIds()
    {
        AddRepo("a").Should().NotBe(AddRepo("b"));
    }

    [SkippableFact]
    public void GetById_WhenMissing_ReturnsNull()
    {
        Db.Repos.GetById(int.MaxValue).Should().BeNull();
    }

    [SkippableFact]
    public void Update_ChangesNameAndUrl()
    {
        var id = AddRepo("old");

        Db.Repos.Update(new Repo { Id = id, Name = "new", Url = "https://example.com/new.git" });

        var repo = Db.Repos.GetById(id)!;
        repo.Name.Should().Be("new");
        repo.Url.Should().Be("https://example.com/new.git");
    }

    [SkippableFact]
    public void SetLastAnalysedAt_RoundTripsTheSameInstant()
    {
        var id = AddRepo();

        Db.Repos.SetLastAnalysedAt(id, SummerUtc);

        ShouldBeSameInstant(Db.Repos.GetById(id)!.LastAnalysedAt, SummerUtc);
    }

    [SkippableFact]
    public void GetAll_OrdersByNameIgnoringCase()
    {
        AddRepo("Beta");
        AddRepo("alpha");

        Db.Repos.GetAll().Select(r => r.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void GetRecentlyAnalysed_ReturnsMostRecentFirst_ExcludesNeverAnalysed_AndHonoursLimit()
    {
        var older = AddRepo("older");
        var newer = AddRepo("newer");
        var newest = AddRepo("newest");
        AddRepo("never");
        Db.Repos.SetLastAnalysedAt(older, SummerUtc);
        Db.Repos.SetLastAnalysedAt(newer, SummerUtc.AddHours(1));
        Db.Repos.SetLastAnalysedAt(newest, SummerUtc.AddHours(2));

        Db.Repos.GetRecentlyAnalysed(2).Select(r => r.Name).Should().Equal("newest", "newer");
    }

    [SkippableFact]
    public void Delete_RemovesRepoWithItsServicesAndApplicationLinks()
    {
        var app = AddApplication();
        var repo = AddRepo();
        AddService(repo, "api");
        Db.ApplicationRepos.Link(app, repo);

        Db.Repos.Delete(repo);

        Db.Repos.GetById(repo).Should().BeNull();
        Db.Services.GetByRepoId(repo).Should().BeEmpty();
        Db.ApplicationRepos.GetReposByApplicationId(app).Should().BeEmpty();
    }
}
