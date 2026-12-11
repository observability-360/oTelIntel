namespace oTelIntel.ViewModels;

public enum FlowStatus
{
    /// <summary>At least one signal was confirmed at the collector.</summary>
    Flowing,
    /// <summary>Signals were counted and none came from this service.</summary>
    NoSignal,
    /// <summary>No signal could be determined (the collector isn't counting any of them).</summary>
    NotDetermined
}

public enum FlowBoardState
{
    /// <summary>No valid application and cluster pair selected yet.</summary>
    NoSelection,
    /// <summary>Valid pair, but no readable verification run exists for it.</summary>
    NotVerified,
    Verified
}

public record FlowOption(int Id, string Name);

public record FlowServiceRow(
    string Name,
    bool FoundInCluster,
    bool? EmittingTraces,
    bool? EmittingMetrics,
    bool? EmittingLogs,
    FlowStatus Status);

public class FlowViewModel
{
    public IReadOnlyList<FlowOption> Applications { get; init; } = [];
    /// <summary>Clusters linked to the selected application; empty until one is selected.</summary>
    public IReadOnlyList<FlowOption> Clusters { get; init; } = [];
    public int? SelectedApplicationId { get; init; }
    public int? SelectedClusterId { get; init; }

    public FlowBoardState State { get; init; } = FlowBoardState.NoSelection;
    public DateTime? VerifiedAt { get; init; }
    public bool RunSucceeded { get; init; }
    public string? RunErrorMessage { get; init; }
    public IReadOnlyList<FlowServiceRow> Services { get; init; } = [];
}
