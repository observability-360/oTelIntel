using Microsoft.AspNetCore.Mvc;
using oTelIntel.Data;
using oTelIntel.Models;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

public class ApplicationsController(
    IApplicationRepository applicationRepository,
    IRepoRepository repoRepository,
    IApplicationRepoRepository applicationRepoRepository,
    IClusterRepository clusterRepository,
    IApplicationClusterRepository applicationClusterRepository) : Controller
{
    public IActionResult Index()
    {
        var apps = applicationRepository.GetAll();
        return View(apps);
    }

    [HttpGet]
    public IActionResult Create() => View(new CreateApplicationViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Create(CreateApplicationViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        applicationRepository.Insert(new Application
        {
            Name        = model.Name.Trim(),
            Description = model.Description.Trim(),
            IsActive    = model.IsActive
        });

        TempData["Success"] = $"Application \"{model.Name}\" created successfully.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Edit(int id)
    {
        var app = applicationRepository.GetById(id);
        if (app is null)
            return NotFound();

        var allRepos       = repoRepository.GetAll().ToList();
        var linkedRepos    = applicationRepoRepository.GetReposByApplicationId(id).ToList();
        var linkedRepoIds  = linkedRepos.Select(r => r.Id).ToHashSet();

        var allClusters         = clusterRepository.GetAll().ToList();
        var linkedClusters      = applicationClusterRepository.GetClustersByApplicationId(id).ToList();
        var linkedClusterIds    = linkedClusters.Select(c => c.Id).ToHashSet();

        return View(new EditApplicationViewModel
        {
            Id               = app.Id,
            Name             = app.Name,
            Description      = app.Description,
            IsActive         = app.IsActive,
            LinkedRepos      = linkedRepos,
            UnlinkedRepos    = allRepos.Where(r => !linkedRepoIds.Contains(r.Id)).ToList(),
            LinkedClusters   = linkedClusters,
            UnlinkedClusters = allClusters.Where(c => !linkedClusterIds.Contains(c.Id)).ToList()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Edit(EditApplicationViewModel model)
    {
        if (!ModelState.IsValid)
        {
            var allRepos      = repoRepository.GetAll().ToList();
            var linkedRepos   = applicationRepoRepository.GetReposByApplicationId(model.Id).ToList();
            var linkedRepoIds = linkedRepos.Select(r => r.Id).ToHashSet();

            var allClusters      = clusterRepository.GetAll().ToList();
            var linkedClusters   = applicationClusterRepository.GetClustersByApplicationId(model.Id).ToList();
            var linkedClusterIds = linkedClusters.Select(c => c.Id).ToHashSet();

            model.LinkedRepos      = linkedRepos;
            model.UnlinkedRepos    = allRepos.Where(r => !linkedRepoIds.Contains(r.Id)).ToList();
            model.LinkedClusters   = linkedClusters;
            model.UnlinkedClusters = allClusters.Where(c => !linkedClusterIds.Contains(c.Id)).ToList();
            return View(model);
        }

        var existing = applicationRepository.GetById(model.Id);
        if (existing is null)
            return NotFound();

        applicationRepository.Update(new Application
        {
            Id          = model.Id,
            Name        = model.Name.Trim(),
            Description = model.Description.Trim(),
            IsActive    = model.IsActive
        });

        TempData["Success"] = $"Application \"{model.Name}\" updated successfully.";
        return RedirectToAction(nameof(Index));
    }
}
