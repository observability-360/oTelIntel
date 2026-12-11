using System.ComponentModel.DataAnnotations;
using oTelIntel.Models;

namespace oTelIntel.ViewModels;

public class EditApplicationViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Name is required.")]
    [StringLength(70, ErrorMessage = "Name cannot exceed 70 characters.")]
    [Display(Name = "Application Name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(255, ErrorMessage = "Description cannot exceed 255 characters.")]
    public string Description { get; set; } = string.Empty;

    [Display(Name = "Active")]
    public bool IsActive { get; set; }

    public IReadOnlyList<Repo> LinkedRepos { get; set; } = [];
    public IReadOnlyList<Repo> UnlinkedRepos { get; set; } = [];

    public IReadOnlyList<Cluster> LinkedClusters { get; set; } = [];
    public IReadOnlyList<Cluster> UnlinkedClusters { get; set; } = [];
}
