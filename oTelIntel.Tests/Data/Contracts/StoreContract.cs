using FluentAssertions;
using FluentAssertions.Equivalency;
using oTelIntel.Models;
using oTelIntel.Tests.Data;

namespace oTelIntel.Tests.Data.Contracts;

/// <summary>
/// Base for the repository contracts: one provider's repositories plus helpers that create the
/// parent rows foreign keys require. Each contract is run once per provider by a sealed subclass.
/// </summary>
public abstract class StoreContract(StoreProvider provider) : IDisposable
{
    /// <summary>A UTC instant in July, when UK local time is an hour ahead, with full 7-digit precision.</summary>
    protected static readonly DateTime SummerUtc = new DateTime(2026, 7, 1, 12, 30, 15, DateTimeKind.Utc).AddTicks(1234567);

    protected Stores Db => provider.Stores;

    public void Dispose() => provider.Dispose();

    protected int AddApplication(string name = "App")
    {
        Db.Applications.Insert(new Application { Name = name });
        return Db.Applications.GetAll().Single(a => a.Name == name).Id;
    }

    protected int AddRepo(string name = "repo") =>
        Db.Repos.Insert(new Repo { Name = name, Url = $"https://example.com/{name}.git" });

    protected int AddCluster(string name = "cluster") =>
        Db.Clusters.Insert(new Cluster { Name = name });

    protected int AddService(int repoId, string name, bool include = true)
    {
        Db.Services.Insert(new Service { RepoId = repoId, Name = name, Include = include });
        return Db.Services.GetByRepoId(repoId).Single(s => s.Name == name).Id;
    }

    protected int AddRun(int applicationId, int clusterId, DateTime verifiedAt, bool success = true) =>
        Db.Verifications.InsertRun(applicationId, clusterId, verifiedAt, success);

    protected int CountRows(string table) => provider.CountRows(table);

    protected IReadOnlyList<T> Query<T>(string sql) => provider.Query<T>(sql);

    /// <summary>
    /// The same instant, and a definite kind. An Unspecified kind is treated as local time by
    /// ToUniversalTime but as UTC by ToLocalTime, so it would display an hour out in summer.
    /// </summary>
    protected void ShouldBeSameInstant(DateTime? actual, DateTime expectedUtc)
    {
        actual.Should().NotBeNull();
        actual!.Value.Kind.Should().NotBe(DateTimeKind.Unspecified);
        actual.Value.ToUniversalTime().Should().BeCloseTo(expectedUtc, provider.DatePrecision);
    }

    /// <summary>Equivalence that compares dates at the provider's precision (exact for most).</summary>
    protected EquivalencyOptions<T> AtStorePrecision<T>(EquivalencyOptions<T> options) =>
        options.Using<DateTime>(ctx => ctx.Subject.Should().BeCloseTo(ctx.Expectation, provider.DatePrecision))
               .WhenTypeIs<DateTime>();
}
