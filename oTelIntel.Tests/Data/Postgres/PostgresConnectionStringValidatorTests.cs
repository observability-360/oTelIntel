using FluentAssertions;
using oTelIntel.Data;
using oTelIntel.Data.Postgres;
using oTelIntel.Models;

namespace oTelIntel.Tests.Data.Postgres;

public class PostgresConnectionStringValidatorTests
{
    [Fact]
    public void Check_WithSecureConnectionString_IsValidWithNoWarnings()
    {
        var check = PostgresConnectionStringValidator.Check("Host=pg.example.com;Database=telemetry;Username=u;Password=p;SSL Mode=VerifyFull");

        check.IsValid.Should().BeTrue();
        check.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void Check_WithVerifyCA_IsValidWithNoWarnings()
    {
        var check = PostgresConnectionStringValidator.Check("Host=pg;SSL Mode=VerifyCA");

        check.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void Check_WithUnknownKeyword_ReturnsError()
    {
        var check = PostgresConnectionStringValidator.Check("Host=pg;NotAKeyword=1");

        check.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Check_WithMalformedString_ReturnsError()
    {
        var check = PostgresConnectionStringValidator.Check("this is not a connection string");

        check.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Check_WithSqlServerConnectionString_ReturnsError()
    {
        // The most likely mistake: SQL Server chosen on the page but PostgreSQL ticked, or the reverse.
        var check = PostgresConnectionStringValidator.Check("Server=sql;Database=otel;Encrypt=True");

        check.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Check_WithoutHost_ReturnsError()
    {
        var check = PostgresConnectionStringValidator.Check("Database=telemetry;SSL Mode=VerifyFull");

        check.Error.Should().Contain("Host");
    }

    [Fact]
    public void Check_WithInvalidValue_DoesNotEchoSecretInError()
    {
        var check = PostgresConnectionStringValidator.Check("Host=pg;Password=SuperSecret123;SSL Mode=banana");

        check.IsValid.Should().BeFalse();
        check.Error.Should().NotContain("SuperSecret123");
    }

    [Theory]
    [InlineData("Disable")]
    [InlineData("Allow")]
    [InlineData("Prefer")]
    public void Check_WithEncryptionNotEnforced_WarnsItMayBeUnencrypted(string sslMode)
    {
        var check = PostgresConnectionStringValidator.Check($"Host=pg;SSL Mode={sslMode}");

        check.IsValid.Should().BeTrue();
        check.Warnings.Should().ContainSingle(w => w.Contains("unencrypted"));
    }

    [Fact]
    public void Check_WithoutSslMode_WarnsBecauseTheDefaultIsPrefer()
    {
        var check = PostgresConnectionStringValidator.Check("Host=pg");

        check.Warnings.Should().ContainSingle(w => w.Contains("Prefer"));
    }

    [Fact]
    public void Check_WithRequire_WarnsServerIdentityIsNotVerified()
    {
        var check = PostgresConnectionStringValidator.Check("Host=pg;SSL Mode=Require");

        check.Warnings.Should().ContainSingle(w => w.Contains("not verified"));
    }

    [Theory]
    [InlineData(StorageProvider.SqlServer, "Server=sql;Encrypt=True", true)]
    [InlineData(StorageProvider.Postgres, "Host=pg;SSL Mode=VerifyFull", true)]
    [InlineData(StorageProvider.Postgres, "Server=sql;Encrypt=True", false)]
    [InlineData(StorageProvider.Sqlite, "Data Source=x.db", false)]
    public void ConnectionStringValidator_UsesTheCheckForTheChosenDatabase(StorageProvider provider, string connectionString, bool valid)
    {
        ConnectionStringValidator.Check(provider, connectionString).IsValid.Should().Be(valid);
    }
}
