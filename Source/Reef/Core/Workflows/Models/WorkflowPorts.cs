namespace Reef.Core.Workflows.Models;

public static class WorkflowPorts
{
    public const string Main = "main";
    public const string Error = "error";
    public static readonly string[] Single = [Main];
    public static readonly string[] None = [];
}
