using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using oTelIntel.Data;
using oTelIntel.Models;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

public class HomeController(
    IApplicationRepository applicationRepository,
    IRepoRepository repoRepository,
    IClusterRepository clusterRepository,
    IVerificationRepository verificationRepository) : Controller
{
    public IActionResult Index()
    {
        var apps     = applicationRepository.GetAll().ToList();
        var repos    = repoRepository.GetAll().ToList();
        var clusters = clusterRepository.GetAll().ToList();

        var model = new DashboardViewModel
        {
            TotalApplications  = apps.Count,
            ActiveApplications = apps.Count(a => a.IsActive),
            TotalRepos         = repos.Count,
            AnalysedRepos      = repos.Count(r => r.LastAnalysedAt.HasValue),
            TotalClusters      = clusters.Count,
            VerifiedClusters   = verificationRepository.CountVerifiedClusters(),
            RecentAnalyses     = repoRepository.GetRecentlyAnalysed(5),
            RecentVerifications = verificationRepository.GetRecentLatestPerPair(5)
        };

        return View(model);
    }

    public IActionResult About() => View();

    public IActionResult Help() => View();

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
