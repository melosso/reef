using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reef.Core.Workflows.Engine;

// JavaScript numbers are doubles. A number without an exact double is written as text
public sealed class ExactNumberConverter<T> : JsonConverter<T> where T : struct, INumber<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var text = value.ToString(null, CultureInfo.InvariantCulture);
        var rounded = double.CreateChecked(value).ToString("R", CultureInfo.InvariantCulture);
        if (decimal.TryParse(rounded, NumberStyles.Float, CultureInfo.InvariantCulture, out var back) && back == decimal.CreateChecked(value))
            writer.WriteRawValue(text);
        else
            writer.WriteStringValue(text);
    }
}
