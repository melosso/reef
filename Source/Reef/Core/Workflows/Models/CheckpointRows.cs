namespace Reef.Core.Workflows.Models;

// Which rows in a checkpoint are the same row, and where they came from
public class CheckpointRows
{
    public bool TracksSteps { get; init; }
    // The row number at each place in the saved lists
    public List<int> Positions { get; init; } = [];
    public List<Dictionary<string, object?>> Others { get; init; } = [];
    // A row number followed by the numbers of the rows it was made from
    public List<int[]> Links { get; init; } = [];
    public Dictionary<string, List<int>> Steps { get; init; } = [];
    public List<CheckpointFailure> Failures { get; init; } = [];
    public List<SyncReservation> Reservations { get; init; } = [];
}
