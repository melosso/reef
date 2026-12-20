using FluentAssertions;
using Reef.Helpers;

namespace Reef.Tests.Helpers;

public class EnvFileTests
{
    [Theory]
    [InlineData("CORS_ORIGIN=https://a.example", "https://a.example")]
    [InlineData("export CORS_ORIGIN = https://a.example ", "https://a.example")]
    [InlineData("CORS_ORIGIN=\"a # b\" # note", "a # b")]
    [InlineData("CORS_ORIGIN='a=b=='", "a=b==")]
    [InlineData("CORS_ORIGIN=a#b # note", "a#b")]
    [InlineData("CORS_ORIGIN= # note", "")]
    public void ValuesAreReadWithoutQuotesAndComments(string line, string expected) =>
        EnvFile.Parse(["# comment", "", "no value", line]).Should().Equal(new Dictionary<string, string> { ["CORS_ORIGIN"] = expected });

    [Theory]
    [InlineData("DATABASE_PATH", "REEF_DATABASE_PATH")]
    [InlineData("Reef__DatabasePath", "DATABASE_PATH")]
    [InlineData("ALLOWED_ORIGINS", "CORS_ORIGIN")]
    [InlineData("ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT")]
    public void TheEnvironmentWinsInAnyNameForm(string inEnvironment, string inFile)
    {
        var file = new Dictionary<string, string> { [inFile] = "file", ["JWT_SECRET_KEY"] = "file" };

        EnvFile.Missing(file, new Dictionary<string, string> { [inEnvironment] = "env" }).Keys.Should().Equal("JWT_SECRET_KEY");
        EnvFile.Missing(file, new Dictionary<string, string> { [inEnvironment] = "" }).Keys.Should().BeEquivalentTo(file.Keys);
    }

    [Fact]
    public void TheFileInTheLaunchFolderSetsTheEnvironment()
    {
        var folder = Directory.CreateTempSubdirectory("reef-env").FullName;
        var name = $"REEF_TEST_{Guid.NewGuid():N}";
        File.WriteAllText(Path.Combine(folder, ".env"), $"{name}=from-file");
        try
        {
            EnvFile.Load(folder).Should().Be(Path.Combine(folder, ".env"));
            Environment.GetEnvironmentVariable(name).Should().Be("from-file");
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
            Directory.Delete(folder, true);
        }
    }
}
