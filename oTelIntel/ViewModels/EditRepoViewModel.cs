using System.ComponentModel.DataAnnotations;
using oTelIntel.Models;
using oTelIntel.Validation;

namespace oTelIntel.ViewModels;

public class EditRepoViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Name is required.")]
    [StringLength(150, ErrorMessage = "Name cannot exceed 150 characters.")]
    [Display(Name = "Repository Name")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "URL is required.")]
    [StringLength(500, ErrorMessage = "URL cannot exceed 500 characters.")]
    [GitUrl]
    [Display(Name = "Repository URL")]
    public string Url { get; set; } = string.Empty;

    [SourcePath]
    [RegularExpression(SourcePathValidator.AllowedCharactersPattern,
        ErrorMessage = "The source directory may only contain letters, digits, '.', '_', '-' and '/'.")]
    [Display(Name = "Source Directory")]
    public string? SourcePath { get; set; }

    public DateTime? LastAnalysedAt { get; set; }

    public IReadOnlyList<Application> LinkedApplications { get; set; } = [];
}
