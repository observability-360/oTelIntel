using FluentAssertions;
using oTelIntel.Tests.Data.Contracts;

namespace oTelIntel.Tests.Data.Postgres;

/// <summary>
/// The test-only translation of the contracts' PascalCase SQL. A mistake here would make the
/// Postgres contracts test the wrong thing, so it is checked on its own. No Docker needed.
/// </summary>
public class PostgresStoreProviderTests
{
    [Theory]
    [InlineData("Applications", "applications")]
    [InlineData("VerificationServiceIssues", "verification_service_issues")]
    [InlineData("K8sServiceName", "k8s_service_name")]
    [InlineData("Seq", "seq")]
    public void ToSnakeCase_ConvertsPascalCaseNames(string name, string expected)
    {
        PostgresStoreProvider.ToSnakeCase(name).Should().Be(expected);
    }

    [Fact]
    public void ToSnakeCaseIdentifiers_RewritesNamesButNotKeywords()
    {
        PostgresStoreProvider.ToSnakeCaseIdentifiers(
                "SELECT Message FROM VerificationServiceIssues WHERE VerificationServiceId = 7 ORDER BY Seq")
            .Should().Be("SELECT message FROM verification_service_issues WHERE verification_service_id = 7 ORDER BY seq");
    }
}
