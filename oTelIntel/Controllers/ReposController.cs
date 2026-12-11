using Microsoft.AspNetCore.Mvc;
using oTelIntel.Data;
using oTelIntel.Models;
using oTelIntel.Services;
using oTelIntel.Validation;
using oTelIntel.ViewModels;

namespace oTelIntel.Controllers;

public class ReposController(
    IApplicationRepository applicationRepository,
    IRepoRepository repoRepository,
    IApplicationRepoRepository applicationRepoRepository,
    IServiceRepository serviceRepository,
    RepoAnalysisService analysisService) : Controller
{
    public IActionResult Index(int? applicationId = null)
    {
        if (applicationId.HasValue)
        {
            var app = applicationRepository.GetById(applicationId.Value);
            if (app is null)
                return NotFound();

            var rows = applicationRepoRepository
                .GetReposByApplicationId(applicationId.Value)
                .Select(r => new RepoWithApplicationsRow(r, applicationRepoRepository.GetApplicationsForRepo(r.Id).ToList()))
                .ToList();

            return View(new RepoIndexViewModel
            {
                Rows                  = rows,
                FilterApplicationId   = app.Id,
                FilterApplicationName = app.Name
            });
        }
        else
        {
            var rows = repoRepository.GetAll()
                .Select(r => new RepoWithApplicationsRow(r, applicationRepoRepository.GetApplicationsForRepo(r.Id).ToList()))
                .ToList();

            return View(new RepoIndexViewModel { Rows = rows });
        }
    }

    [HttpGet]
    public IActionResult Create(int? applicationId = null)
    {
        var model = new CreateRepoViewModel { ApplicationId = applicationId };

        if (applicationId.HasValue)
        {
            var app = applicationRepository.GetById(applicationId.Value);
            if (app is null)
                return NotFound();

            model.ApplicationName = app.Name;
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateRepoViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        var sourcePath = SourcePathValidator.Normalise(model.SourcePath);
        var repoId = repoRepository.Insert(new Repo
        {
            Name       = model.Name.Trim(),
            Url        = model.Url.Trim(),
            SourcePath = sourcePath
        });

        if (model.ApplicationId.HasValue)
            applicationRepoRepository.Link(model.ApplicationId.Value, repoId);

        if (model.AnalyseNow)
        {
            var result = await analysisService.AnalyseAsync(repoId, model.Url.Trim(), sourcePath);

            if (result.Success)
                repoRepository.SetLastAnalysedAt(repoId, DateTime.UtcNow);

            TempData[result.Success ? "Success" : "Warning"] = result.Success
                ? $"Repository \"{model.Name}\" added and analysed — {result.ServicesFound} service(s) found."
                : $"Repository \"{model.Name}\" added, but analysis failed: {result.ErrorMessage}";
        }
        else
        {
            TempData["Success"] = $"Repository \"{model.Name}\" added successfully.";
        }

        return RedirectToAction(nameof(Edit), new { id = repoId });
    }

    [HttpGet]
    public IActionResult Edit(int id)
    {
        var repo = repoRepository.GetById(id);
        if (repo is null)
            return NotFound();

        ViewBag.Services = serviceRepository.GetByRepoId(id).ToList();

        return View(new EditRepoViewModel
        {
            Id                 = repo.Id,
            Name               = repo.Name,
            Url                = repo.Url,
            SourcePath         = repo.SourcePath,
            LastAnalysedAt     = repo.LastAnalysedAt,
            LinkedApplications = applicationRepoRepository.GetApplicationsForRepo(id).ToList()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Edit(EditRepoViewModel model)
    {
        if (!ModelState.IsValid)
        {
            ViewBag.Services = serviceRepository.GetByRepoId(model.Id).ToList();
            model.LinkedApplications = applicationRepoRepository.GetApplicationsForRepo(model.Id).ToList();
            return View(model);
        }

        var existing = repoRepository.GetById(model.Id);
        if (existing is null)
            return NotFound();

        repoRepository.Update(new Repo
        {
            Id         = model.Id,
            Name       = model.Name.Trim(),
            Url        = model.Url.Trim(),
            SourcePath = SourcePathValidator.Normalise(model.SourcePath)
        });

        TempData["Success"] = $"Repository \"{model.Name}\" updated successfully.";
        return RedirectToAction(nameof(Edit), new { id = model.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Delete(int id)
    {
        var repo = repoRepository.GetById(id);
        if (repo is null)
            return NotFound();

        serviceRepository.DeleteByRepoId(id);
        repoRepository.Delete(id);
        var filesError = analysisService.DeleteRepoFiles(id);

        if (filesError is not null)
            TempData["Warning"] = filesError;
        else
            TempData["Success"] = $"Repository \"{repo.Name}\" deleted successfully.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult SetServiceInclude(int serviceId, int repoId, bool include, bool returnToEdit = false)
    {
        serviceRepository.SetInclude(serviceId, include);
        var repo = repoRepository.GetById(repoId);
        if (repo is null)
            return NotFound();

        return returnToEdit
            ? RedirectToAction(nameof(Edit), new { id = repoId })
            : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Analyse(int id)
    {
        var repo = repoRepository.GetById(id);
        if (repo is null)
            return NotFound();

        var result = await analysisService.AnalyseAsync(id, repo.Url, repo.SourcePath);

        if (result.Success)
            repoRepository.SetLastAnalysedAt(id, DateTime.UtcNow);

        TempData[result.Success ? "Success" : "Warning"] = result.Success
            ? $"Analysis complete — {result.ServicesFound} service(s) found."
            : $"Analysis failed: {result.ErrorMessage}";

        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult LinkToApplication(int applicationId, int repoId)
    {
        applicationRepoRepository.Link(applicationId, repoId);
        return RedirectToAction("Edit", "Applications", new { id = applicationId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult UnlinkFromApplication(int applicationId, int repoId)
    {
        applicationRepoRepository.Unlink(applicationId, repoId);
        return RedirectToAction("Edit", "Applications", new { id = applicationId });
    }
}
