using System.Diagnostics.CodeAnalysis;
using Scriban;
using Scriban.Parsing;
using Scriban.Runtime;

namespace Reef.Core.Workflows.Engine;

// Looks up the matching row only when an expression asks for it
public class StepOutput(Func<SourceSpan, object?> item) : ScriptObject
{
    public override bool TryGetValue(TemplateContext? context, SourceSpan span, string member, [MaybeNullWhen(false)] out object value)
    {
        if (member != "item")
            return base.TryGetValue(context!, span, member, out value);
        value = item(span)!;
        return true;
    }
}
