using System.ComponentModel.DataAnnotations;

namespace oTelIntel.ViewModels;

public class EditClusterViewModel : IValidatableObject
{
    /// <summary>
    /// Submitted when the user leaves existing kubeconfig content unchanged.
    /// The controller substitutes the stored value on POST; this sentinel never reaches the DB.
    /// </summary>
    public const string ContentUnchangedSentinel = "__KUBECONFIG_UNCHANGED__";

    public int Id { get; set; }

    /// <summary>
    /// Set when the cluster is being edited from within an application's context.
    /// Controls breadcrumb navigation and enables the verification panel.
    /// </summary>
    public int? ApplicationId { get; set; }
    public string? ApplicationName { get; set; }

    public DateTime? LastVerifiedAt { get; set; }

    [Required(ErrorMessage = "Name is required.")]
    [StringLength(150, ErrorMessage = "Name cannot exceed 150 characters.")]
    [Display(Name = "Cluster Name")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Use In-Cluster Config")]
    public bool UseInClusterConfig { get; set; }

    [StringLength(65536, ErrorMessage = "Kubeconfig content cannot exceed 64 KB.")]
    [Display(Name = "Kubeconfig Content")]
    public string? KubeConfigContent { get; set; }

    [Required(ErrorMessage = "Namespace is required.")]
    [StringLength(100, ErrorMessage = "Namespace cannot exceed 100 characters.")]
    [Display(Name = "Kubernetes Namespace")]
    public string Namespace { get; set; } = "default";

    [Required(ErrorMessage = "Collector service name is required.")]
    [StringLength(150, ErrorMessage = "Collector service name cannot exceed 150 characters.")]
    [Display(Name = "OTel Collector Service Name")]
    public string CollectorServiceName { get; set; } = "opentelemetry-collector";

    [Range(1, 65535, ErrorMessage = "Port must be between 1 and 65535.")]
    [Display(Name = "Count Connector Port")]
    public int CountConnectorPort { get; set; } = 8889;

    [Range(1, 10, ErrorMessage = "Scrape attempts must be between 1 and 10.")]
    [Display(Name = "Scrape Attempts")]
    public int CountConnectorScrapeAttempts { get; set; } = 3;

    [Range(1, 30, ErrorMessage = "Scrape delay must be between 1 and 30 seconds.")]
    [Display(Name = "Scrape Delay (seconds)")]
    public int CountConnectorScrapeDelaySeconds { get; set; } = 5;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!UseInClusterConfig &&
            string.IsNullOrWhiteSpace(KubeConfigContent) &&
            KubeConfigContent != ContentUnchangedSentinel)
            yield return new ValidationResult(
                "Kubeconfig content is required when not using in-cluster config.",
                [nameof(KubeConfigContent)]);
    }
}
