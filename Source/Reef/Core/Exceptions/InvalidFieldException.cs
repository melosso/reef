namespace Reef.Core.Exceptions;

public sealed class InvalidFieldException(string field, string message) : InvalidOperationException(message)
{
    public string Field { get; } = field;
}
