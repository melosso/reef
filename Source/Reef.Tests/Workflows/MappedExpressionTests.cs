using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Xunit;

namespace Reef.Tests.Workflows;

public class MappedExpressionTests
{
    [Theory(DisplayName = "Expressions dragged from the input table read the nested value")]
    [InlineData("{{ json.monitors[0].name }}")]
    [InlineData("{{ json['up time'][0].end }}")]
    [InlineData(@"{{ json['it\'s'] }}")]
    public void ReadsNestedValue(string expression)
    {
        List<object?> List(string key) => [new Dictionary<string, object?> { [key] = "blog" }];
        var row = new Dictionary<string, object?> { ["monitors"] = List("name"), ["up time"] = List("end"), ["it's"] = "blog" };
        var scope = new ExpressionScope(new WorkflowDocument(), 1, new Dictionary<string, Dictionary<string, WorkflowItems>>(), 0, row);
        Assert.Equal("blog", WorkflowExpressions.Value(expression, "Value", scope));
    }
}
