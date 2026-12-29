using Reef.Core.Exceptions;

namespace Reef.Api;

// Names the form field that the message is about
public static class FieldProblem
{
    public static IResult Result(string field, string message, int statusCode = StatusCodes.Status400BadRequest) =>
        Results.Json(new { success = false, error = message, message, errors = new[] { new { field, message } } }, statusCode: statusCode);

    public static IResult Result(InvalidOperationException ex) =>
        ex is InvalidFieldException invalid ? Result(invalid.Field, ex.Message) : Results.BadRequest(new { error = ex.Message });
}
