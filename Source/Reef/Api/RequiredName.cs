namespace Reef.Api;

// Blank and very long names are answered with 400 and a field error
public static class RequiredName
{
    public const int MaxLength = 200;

    public static string? Problem(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Enter a name" : name.Length > MaxLength ? $"Use at most {MaxLength} characters for the name" : null;

    public static IResult? Check(string? name) =>
        Problem(name) is { } message ? Results.BadRequest(new { message, errors = new[] { new { field = "Name", message } } }) : null;
}
