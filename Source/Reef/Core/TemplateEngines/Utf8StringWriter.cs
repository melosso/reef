using System.Text;

namespace Reef.Core.TemplateEngines;

internal sealed class Utf8StringWriter : StringWriter
{
    public override Encoding Encoding => Encoding.UTF8;
}
