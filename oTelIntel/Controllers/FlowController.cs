using Microsoft.AspNetCore.Mvc;
using oTelIntel.Data;
using oTelIntel.Services;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

/// <summary>
/// Shows the latest verification run for one application/cluster pair chosen by the user.
/// Nothing is loaded until a valid pair is selected — a run is too large to list them all.
/// </summary>
public class FlowController(
    IApplicationRepository applicationRepository,
    IApplicationClusterRepository applicationClusterRepository,
    IVerificationRepository verificationRepository) : Controller
{
    [HttpGet]
    public IActionResult Index(int? applicationId, int? clusterId)
    {
        var applications = applicationRepository.GetAll()
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new FlowOption(a.Id, a.Name))
            .ToList();

        // Ids come from the query string: only accept ones that exist and are linked.
        if (applicationId is not { } appId || applications.All(a => a.Id != appId))
            return View(new FlowViewModel { Applications = applications });

        var clusters = applicationClusterRepository.GetClustersByApplicationId(appId)
            .Select(c => new FlowOption(c.Id, c.Name))
            .ToList();

        if (clusterId is not { } clId || clusters.All(c => c.Id != clId))
            return View(new FlowViewModel
            {
                Applications = applications,
                Clusters = clusters,
                SelectedApplicationId = appId
            });

        var latest = verificationRepository.GetLatest(appId, clId);
        var result = latest?.Result;

        return View(new FlowViewModel
        {
            Applications = applications,
            Clusters = clusters,
            SelectedApplicationId = appId,
            SelectedClusterId = clId,
            State = result is null ? FlowBoardState.NotVerified : FlowBoardState.Verified,
            VerifiedAt = latest?.VerifiedAt,
            RunSucceeded = result?.Success ?? false,
            RunErrorMessage = result?.ErrorMessage,
            Services = result is null ? [] : FlowBoardBuilder.BuildRows(result)
        });
    }
}
