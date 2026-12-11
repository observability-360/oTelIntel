using FluentAssertions;

namespace oTelIntel.Tests.Data.Contracts;

public abstract class ApplicationRepoRepositoryContract(StoreProvider provider) : StoreContract(provider)
{
    [SkippableFact]
    public void Link_ThenGetReposByApplicationId_ReturnsLinkedReposOrderedIgnoringCase()
    {
        var app = AddApplication();
        var beta = AddRepo("Beta");
        var alpha = AddRepo("alpha");
        AddRepo("unlinked");
        Db.ApplicationRepos.Link(app, beta);
        Db.ApplicationRepos.Link(app, alpha);

        Db.ApplicationRepos.GetReposByApplicationId(app).Select(r => r.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void Link_WhenAlreadyLinked_IsIgnored()
    {
        var app = AddApplication();
        var repo = AddRepo();
        Db.ApplicationRepos.Link(app, repo);

        var act = () => Db.ApplicationRepos.Link(app, repo);

        act.Should().NotThrow();
        Db.ApplicationRepos.GetReposByApplicationId(app).Should().ContainSingle();
    }

    [SkippableFact]
    public void GetApplicationsForRepo_ReturnsLinkedApplicationsOrderedIgnoringCase()
    {
        var repo = AddRepo();
        var beta = AddApplication("Beta");
        var alpha = AddApplication("alpha");
        AddApplication("unlinked");
        Db.ApplicationRepos.Link(beta, repo);
        Db.ApplicationRepos.Link(alpha, repo);

        Db.ApplicationRepos.GetApplicationsForRepo(repo).Select(a => a.Name).Should().Equal("alpha", "Beta");
    }

    [SkippableFact]
    public void Unlink_RemovesOnlyThatLink()
    {
        var app = AddApplication();
        var keep = AddRepo("keep");
        var drop = AddRepo("drop");
        Db.ApplicationRepos.Link(app, keep);
        Db.ApplicationRepos.Link(app, drop);

        Db.ApplicationRepos.Unlink(app, drop);

        Db.ApplicationRepos.GetReposByApplicationId(app).Select(r => r.Name).Should().Equal("keep");
    }

    [SkippableFact]
    public void Unlink_WhenNotLinked_DoesNothing()
    {
        // Arranged outside the lambda: NotThrow would otherwise catch the provider's SkipException.
        var (applicationRepos, app, repo) = (Db.ApplicationRepos, AddApplication(), AddRepo());
        var act = () => applicationRepos.Unlink(app, repo);

        act.Should().NotThrow();
    }
}
