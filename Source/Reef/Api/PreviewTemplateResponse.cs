namespace Reef.Api;

public class PreviewTemplateResponse
{
    public string Preview { get; set; } = string.Empty;
    public byte[]? Pdf { get; set; }
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
}
