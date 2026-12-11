using System.ComponentModel.DataAnnotations;
using FluentAssertions;
using oTelIntel.ViewModels;

namespace oTelIntel.Tests.ViewModels;

public class ClusterViewModelValidationTests
{
    private static IList<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        var ctx = new ValidationContext(model);
        Validator.TryValidateObject(model, ctx, results, validateAllProperties: true);
        return results;
    }

    // ── CreateClusterViewModel ────────────────────────────────────────────────

    [Fact]
    public void CreateCluster_WithInClusterConfig_IsValid()
    {
        var model = new CreateClusterViewModel
        {
            Name               = "prod",
            UseInClusterConfig = true,
            KubeConfigContent  = null
        };

        Validate(model).Should().BeEmpty();
    }

    [Fact]
    public void CreateCluster_WithKubeConfigContent_IsValid()
    {
        var model = new CreateClusterViewModel
        {
            Name               = "prod",
            UseInClusterConfig = false,
            KubeConfigContent  = "apiVersion: v1\nclusters: []"
        };

        Validate(model).Should().BeEmpty();
    }

    [Fact]
    public void CreateCluster_WithoutInClusterConfig_AndNoContent_FailsValidation()
    {
        var model = new CreateClusterViewModel
        {
            Name               = "prod",
            UseInClusterConfig = false,
            KubeConfigContent  = null
        };

        var results = Validate(model);

        results.Should().ContainSingle()
            .Which.MemberNames.Should().Contain(nameof(CreateClusterViewModel.KubeConfigContent));
    }

    [Fact]
    public void CreateCluster_WithoutInClusterConfig_AndWhitespaceContent_FailsValidation()
    {
        var model = new CreateClusterViewModel
        {
            Name               = "prod",
            UseInClusterConfig = false,
            KubeConfigContent  = "   "
        };

        var results = Validate(model);

        results.Should().ContainSingle()
            .Which.MemberNames.Should().Contain(nameof(CreateClusterViewModel.KubeConfigContent));
    }

    [Fact]
    public void CreateCluster_MissingName_FailsValidation()
    {
        var model = new CreateClusterViewModel
        {
            Name               = "",
            UseInClusterConfig = true
        };

        var results = Validate(model);

        results.Should().Contain(r => r.MemberNames.Contains(nameof(CreateClusterViewModel.Name)));
    }

    // ── EditClusterViewModel ──────────────────────────────────────────────────

    [Fact]
    public void EditCluster_WithInClusterConfig_IsValid()
    {
        var model = new EditClusterViewModel
        {
            Id                 = 1,
            Name               = "prod",
            UseInClusterConfig = true,
            KubeConfigContent  = null
        };

        Validate(model).Should().BeEmpty();
    }

    [Fact]
    public void EditCluster_WithoutInClusterConfig_AndNoContent_FailsValidation()
    {
        var model = new EditClusterViewModel
        {
            Id                 = 1,
            Name               = "prod",
            UseInClusterConfig = false,
            KubeConfigContent  = null
        };

        var results = Validate(model);

        results.Should().ContainSingle()
            .Which.MemberNames.Should().Contain(nameof(EditClusterViewModel.KubeConfigContent));
    }

    [Fact]
    public void EditCluster_WithUnchangedSentinel_IsValid()
    {
        // Sentinel means "keep existing stored content" — must pass validation
        var model = new EditClusterViewModel
        {
            Id                 = 1,
            Name               = "prod",
            UseInClusterConfig = false,
            KubeConfigContent  = EditClusterViewModel.ContentUnchangedSentinel
        };

        Validate(model).Should().BeEmpty();
    }
}
