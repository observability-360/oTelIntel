using Microsoft.AspNetCore.Mvc;
using oTelIntel.Data;
using oTelIntel.Models;
using oTelIntel.Services;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

public class ClustersController(
    IApplicationRepository applicationRepository,
    IClusterRepository clusterRepository,
    IApplicationClusterRepository applicationClusterRepository,
    IServiceRepository serviceRepository,
    IVerificationRepository verificationRepository,
    ClusterVerificationService verificationService) : Controller
{
    // ── Standalone cluster management ────────────────────────────────────────

    [HttpGet]
    public IActionResult Index()
    {
        var clusters = clusterRepository.GetAll().ToList();
        return View(clusters);
    }

    [HttpGet]
    public IActionResult Create() => View(new CreateClusterViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Create(CreateClusterViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        clusterRepository.Insert(new Cluster
        {
            Name                             = model.Name.Trim(),
            UseInClusterConfig               = model.UseInClusterConfig,
            KubeConfigContent                = model.UseInClusterConfig ? null : model.KubeConfigContent?.Trim(),
            Namespace                        = model.Namespace.Trim(),
            CollectorServiceName             = model.CollectorServiceName.Trim(),
            CountConnectorPort               = model.CountConnectorPort,
            CountConnectorScrapeAttempts     = model.CountConnectorScrapeAttempts,
            CountConnectorScrapeDelaySeconds = model.CountConnectorScrapeDelaySeconds
        });

        TempData["Success"] = $"Cluster \"{model.Name}\" created successfully.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Edit a cluster. When reached from an application's linked-cluster list,
    /// <paramref name="applicationId"/> is supplied — this enables the verification
    /// panel and sets the breadcrumb back to that application.
    /// </summary>
    [HttpGet]
    public IActionResult Edit(int id, int? applicationId = null)
    {
        var cluster = clusterRepository.GetById(id);
        if (cluster is null)
            return NotFound();

        string? applicationName = null;
        if (applicationId.HasValue)
        {
            var application = applicationRepository.GetById(applicationId.Value);
            if (application is null)
                return NotFound();
            applicationName = application.Name;
        }

        // Results belong to the (application, cluster) pair, so they only exist in application context.
        var latest = applicationId.HasValue
            ? verificationRepository.GetLatest(applicationId.Value, id)
            : null;
        ViewBag.LastVerificationResult = latest?.Result;

        return View(new EditClusterViewModel
        {
            Id                               = cluster.Id,
            ApplicationId                    = applicationId,
            ApplicationName                  = applicationName,
            Name                             = cluster.Name,
            UseInClusterConfig               = cluster.UseInClusterConfig,
            KubeConfigContent                = string.IsNullOrEmpty(cluster.KubeConfigContent)
                                                   ? null
                                                   : EditClusterViewModel.ContentUnchangedSentinel,
            Namespace                        = cluster.Namespace,
            CollectorServiceName             = cluster.CollectorServiceName,
            CountConnectorPort               = cluster.CountConnectorPort,
            CountConnectorScrapeAttempts     = cluster.CountConnectorScrapeAttempts,
            CountConnectorScrapeDelaySeconds = cluster.CountConnectorScrapeDelaySeconds,
            LastVerifiedAt                   = latest?.VerifiedAt
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Edit(EditClusterViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        var existing = clusterRepository.GetById(model.Id);
        if (existing is null)
            return NotFound();

        // "Unchanged" sentinel: leave the stored kubeconfig ciphertext untouched (don't decrypt
        // and re-encrypt). Only applies when not switching to in-cluster config.
        var preserveExisting = !model.UseInClusterConfig
            && model.KubeConfigContent == EditClusterViewModel.ContentUnchangedSentinel;

        clusterRepository.Update(new Cluster
        {
            Id                               = model.Id,
            Name                             = model.Name.Trim(),
            UseInClusterConfig               = model.UseInClusterConfig,
            KubeConfigContent                = model.UseInClusterConfig || preserveExisting
                                                   ? null
                                                   : model.KubeConfigContent?.Trim(),
            Namespace                        = model.Namespace.Trim(),
            CollectorServiceName             = model.CollectorServiceName.Trim(),
            CountConnectorPort               = model.CountConnectorPort,
            CountConnectorScrapeAttempts     = model.CountConnectorScrapeAttempts,
            CountConnectorScrapeDelaySeconds = model.CountConnectorScrapeDelaySeconds,
        }, updateKubeConfig: !preserveExisting);

        TempData["Success"] = $"Cluster \"{model.Name}\" updated successfully.";
        return RedirectToAction(nameof(Edit), new { id = model.Id, applicationId = model.ApplicationId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Delete(int id)
    {
        var cluster = clusterRepository.GetById(id);
        if (cluster is null)
            return NotFound();

        clusterRepository.Delete(id);
        TempData["Success"] = $"Cluster \"{cluster.Name}\" deleted.";
        return RedirectToAction(nameof(Index));
    }

    // ── Application ↔ Cluster associations ───────────────────────────────────

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult LinkToApplication(int applicationId, int clusterId)
    {
        applicationClusterRepository.Link(applicationId, clusterId);
        return RedirectToAction("Edit", "Applications", new { id = applicationId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult UnlinkFromApplication(int applicationId, int clusterId)
    {
        applicationClusterRepository.Unlink(applicationId, clusterId);
        return RedirectToAction("Edit", "Applications", new { id = applicationId });
    }

    // ── Verification (always application-scoped) ──────────────────────────────

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Verify(int id, int applicationId, CancellationToken cancellationToken)
    {
        var result = await RunVerificationAsync(id, applicationId, carryForwardHistory: true, cancellationToken);
        if (result is null)
            return NotFound();

        if (result.Success)
            TempData["Success"] = "Verification completed successfully.";
        else
            TempData["Warning"] = "Verification completed — issues were found. See results below.";

        return RedirectToAction(nameof(Edit), new { id, applicationId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetAndVerify(int id, int applicationId, CancellationToken cancellationToken)
    {
        var result = await RunVerificationAsync(id, applicationId, carryForwardHistory: false, cancellationToken);
        if (result is null)
            return NotFound();

        if (result.Success)
            TempData["Success"] = "Emission history cleared — verification complete.";
        else
            TempData["Warning"] = "Emission history cleared — issues were found. See results below.";

        return RedirectToAction(nameof(Edit), new { id, applicationId });
    }

    /// <summary>
    /// Verifies one application's included services against one cluster and records the run
    /// against that pair. Returns null when the cluster doesn't exist or isn't linked to the
    /// application — a run must never be recorded for an unrelated pair.
    /// </summary>
    private async Task<ClusterVerificationResult?> RunVerificationAsync(
        int clusterId, int applicationId, bool carryForwardHistory, CancellationToken cancellationToken)
    {
        var cluster = clusterRepository.GetById(clusterId);
        if (cluster is null || !applicationClusterRepository.IsLinked(applicationId, clusterId))
            return null;

        var services = serviceRepository.GetByApplicationId(applicationId)
            .Where(s => s.Include)
            .ToList();

        var result = await verificationService.VerifyAsync(cluster, services, cancellationToken);

        // Confirmed signals are sticky, but only within the same application/cluster pair.
        var prior = carryForwardHistory
            ? verificationRepository.GetLatest(applicationId, clusterId)?.Result
            : null;
        EmissionHistory.Merge(result, prior, DateTime.UtcNow);

        verificationRepository.Insert(applicationId, clusterId, result);
        return result;
    }
}
