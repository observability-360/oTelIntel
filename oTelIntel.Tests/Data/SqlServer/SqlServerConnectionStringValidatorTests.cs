using FluentAssertions;
using oTelIntel.Data.SqlServer;

namespace oTelIntel.Tests.Data.SqlServer;

public class SqlServerConnectionStringValidatorTests
{
    [Fact]
    public void Check_WithSecureConnectionString_IsValidWithNoWarnings()
    {
        var check = SqlServerConnectionStringValidator.Check("Server=sql.example.com;Database=telemetry;Encrypt=True;User Id=u;Password=p");

        check.IsValid.Should().BeTrue();
        check.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void Check_WithUnknownKeyword_ReturnsError()
    {
        var check = SqlServerConnectionStringValidator.Check("Server=sql;NotAKeyword=1");

        check.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Check_WithMalformedString_ReturnsError()
    {
        var check = SqlServerConnectionStringValidator.Check("this is not a connection string");

        check.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Check_WithoutServer_ReturnsError()
    {
        var check = SqlServerConnectionStringValidator.Check("Database=telemetry;Encrypt=True");

        check.Error.Should().Contain("server");
    }

    [Fact]
    public void Check_WithInvalidValue_DoesNotEchoSecretInError()
    {
        var check = SqlServerConnectionStringValidator.Check("Server=sql;Password=SuperSecret123;Encrypt=banana");

        check.Error.Should().NotContain("SuperSecret123");
    }

    [Fact]
    public void Check_WithEncryptDisabled_ReturnsWarning()
    {
        var check = SqlServerConnectionStringValidator.Check("Server=sql;Encrypt=False");

        check.IsValid.Should().BeTrue();
        check.Warnings.Should().ContainSingle(w => w.Contains("Encrypt"));
    }

    [Fact]
    public void Check_WithTrustServerCertificate_ReturnsWarning()
    {
        var check = SqlServerConnectionStringValidator.Check("Server=sql;Encrypt=True;TrustServerCertificate=True");

        check.Warnings.Should().ContainSingle(w => w.Contains("TrustServerCertificate"));
    }
}
