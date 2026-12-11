namespace oTelIntel.Security;

/// <summary>
/// Secret-protection configuration, bound from the <c>Secrets</c> section. Supplied through
/// vendor-neutral configuration (environment variable, Kubernetes Secret, Docker secret, or
/// user-secrets) — never committed to source. <see cref="MasterKey"/> protects the Data Protection
/// key ring at rest; if it (and the <c>DataProtectionKeys</c> table) are lost, encrypted
/// kubeconfigs are unrecoverable, so both must be backed up as deployment secrets.
/// </summary>
public sealed class SecretsOptions
{
    public const string SectionName = "Secrets";

    /// <summary>Operator master key. Required outside Development; in Development its absence is
    /// permitted (keys persist unencrypted) with a loud startup warning.</summary>
    public string MasterKey { get; set; } = string.Empty;
}
