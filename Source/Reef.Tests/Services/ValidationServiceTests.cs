using FluentAssertions;
using Reef.Core.Services;

namespace Reef.Tests.Services;

public class ValidationServiceTests
{
    private readonly ValidationService _service = new();

    [Theory]
    [InlineData("UPDATE Orders SET Status = 'Exported' WHERE OrderId <= 3")]
    [InlineData("INSERT INTO ExportLog (RunId) VALUES (1)")]
    [InlineData("DELETE FROM Staging WHERE Id = 1")]
    [InlineData("TRUNCATE TABLE Staging")]
    public async Task ProcessingCommandsMayWrite(string command)
    {
        var (isValid, error, warnings) = await _service.ValidateCommandAsync(command, "Sqlite");
        isValid.Should().BeTrue(error);
        warnings.Should().NotContain(w => w.StartsWith("CRITICAL:"));
    }

    [Fact]
    public async Task ProcessingCommandsMayNotDropObjects()
    {
        var (isValid, _, _) = await _service.ValidateCommandAsync("DROP TABLE Orders", "Sqlite");
        isValid.Should().BeFalse();
    }

    [Fact]
    public async Task ExportQueriesStayReadOnly()
    {
        var (isValid, _, _) = await _service.ValidateQueryAsync("UPDATE Orders SET Status = 'x' WHERE OrderId = 1", "Sqlite");
        isValid.Should().BeFalse();
    }
}
