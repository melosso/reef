using Reef.Core.Models;

namespace Reef.Api;

public class PreviewTemplateRequest
{
    public string Template { get; set; } = string.Empty;
    public QueryTemplateType Type { get; set; }
    public string OutputFormat { get; set; } = string.Empty;
}
