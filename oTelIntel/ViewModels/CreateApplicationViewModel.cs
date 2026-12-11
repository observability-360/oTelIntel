using System.ComponentModel.DataAnnotations;

namespace oTelIntel.ViewModels;

public class CreateApplicationViewModel
{
    [Required(ErrorMessage = "Name is required.")]
    [StringLength(70, ErrorMessage = "Name cannot exceed 70 characters.")]
    [Display(Name = "Application Name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(255, ErrorMessage = "Description cannot exceed 255 characters.")]
    public string Description { get; set; } = string.Empty;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;
}
