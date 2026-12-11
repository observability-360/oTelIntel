namespace oTelIntel.Models;

/// <summary>One verification run of an application's services against one cluster.</summary>
public class Verification
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int ClusterId { get; set; }
    public DateTime VerifiedAt { get; set; }
    public bool Success { get; set; }
    public ClusterVerificationResult Result { get; set; } = new();
}

/// <summary>Latest run for an application/cluster pair, with names for display.</summary>
public class VerificationSummary
{
    public int ApplicationId { get; set; }
    public string ApplicationName { get; set; } = string.Empty;
    public int ClusterId { get; set; }
    public string ClusterName { get; set; } = string.Empty;
    public DateTime VerifiedAt { get; set; }
    public bool Success { get; set; }
}
