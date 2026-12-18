namespace Reef.Core.Workflows.Models;

public class WorkflowNote
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 240;
    public double Height { get; set; } = 160;
    public string Text { get; set; } = "";
}
