using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reef.Core.Workflows.Engine;

// Tags every value that json cannot carry by itself, so a resumed run sees the same .NET types it paused with
public class CheckpointValueConverter : JsonConverter<object>
{
    private const string Tag = "$t";
    private const string Value = "v";

    public override bool HandleNull => true;

    public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                return;
            case string text:
                writer.WriteStringValue(text);
                return;
            case bool flag:
                writer.WriteBooleanValue(flag);
                return;
            case List<Dictionary<string, object?>> rows:
                Tagged(writer, "rows", () => Items(writer, rows, options));
                return;
            case IDictionary<string, object?> map:
                Tagged(writer, "map", () => Map(writer, map, options));
                return;
            case JsonElement element:
                Tagged(writer, "json", () => element.WriteTo(writer));
                return;
            case byte[] bytes:
                Tagged(writer, "bytes", () => writer.WriteBase64StringValue(bytes));
                return;
            case IEnumerable list:
                Tagged(writer, "list", () => Items(writer, list.Cast<object?>(), options));
                return;
        }
        var (tag, text2) = value switch
        {
            DBNull => ("dbnull", ""),
            int i => ("int", i.ToString(CultureInfo.InvariantCulture)),
            long l => ("long", l.ToString(CultureInfo.InvariantCulture)),
            short s => ("short", s.ToString(CultureInfo.InvariantCulture)),
            byte b => ("byte", b.ToString(CultureInfo.InvariantCulture)),
            sbyte sb => ("sbyte", sb.ToString(CultureInfo.InvariantCulture)),
            ushort us => ("ushort", us.ToString(CultureInfo.InvariantCulture)),
            uint ui => ("uint", ui.ToString(CultureInfo.InvariantCulture)),
            ulong ul => ("ulong", ul.ToString(CultureInfo.InvariantCulture)),
            decimal m => ("decimal", m.ToString(CultureInfo.InvariantCulture)),
            double d => ("double", d.ToString("R", CultureInfo.InvariantCulture)),
            float f => ("float", f.ToString("R", CultureInfo.InvariantCulture)),
            char c => ("char", c.ToString()),
            DateTime dt => ("datetime", dt.ToString("O", CultureInfo.InvariantCulture)),
            DateTimeOffset dto => ("datetimeoffset", dto.ToString("O", CultureInfo.InvariantCulture)),
            DateOnly date => ("date", date.ToString("O", CultureInfo.InvariantCulture)),
            TimeOnly time => ("time", time.ToString("O", CultureInfo.InvariantCulture)),
            TimeSpan span => ("timespan", span.ToString("c", CultureInfo.InvariantCulture)),
            Guid guid => ("guid", guid.ToString("D")),
            _ => throw new NotSupportedException($"A checkpoint cannot keep values of type {value.GetType().Name}")
        };
        Tagged(writer, tag, () => writer.WriteStringValue(text2));
    }

    public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.True:
                return true;
            case JsonTokenType.False:
                return false;
            case JsonTokenType.StartObject:
                break;
            default:
                throw new JsonException($"Unexpected {reader.TokenType} in a checkpoint");
        }
        reader.Read();
        if (reader.TokenType != JsonTokenType.PropertyName || reader.GetString() != Tag)
            throw new JsonException("A checkpoint value has no type tag");
        reader.Read();
        var tag = reader.GetString();
        reader.Read();
        reader.Read();
        object? value = tag switch
        {
            "rows" => ReadList(ref reader, options).Select(r => (Dictionary<string, object?>)r!).ToList(),
            "list" => ReadList(ref reader, options),
            "map" => ReadMap(ref reader, options),
            "bytes" => reader.GetBytesFromBase64(),
            "json" => JsonDocument.ParseValue(ref reader).RootElement.Clone(),
            _ => Scalar(tag, reader.GetString()!)
        };
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndObject)
            throw new JsonException("A checkpoint value has extra fields");
        return value;
    }

    private static object Scalar(string? tag, string text) => tag switch
    {
        "dbnull" => DBNull.Value,
        "int" => int.Parse(text, CultureInfo.InvariantCulture),
        "long" => long.Parse(text, CultureInfo.InvariantCulture),
        "short" => short.Parse(text, CultureInfo.InvariantCulture),
        "byte" => byte.Parse(text, CultureInfo.InvariantCulture),
        "sbyte" => sbyte.Parse(text, CultureInfo.InvariantCulture),
        "ushort" => ushort.Parse(text, CultureInfo.InvariantCulture),
        "uint" => uint.Parse(text, CultureInfo.InvariantCulture),
        "ulong" => ulong.Parse(text, CultureInfo.InvariantCulture),
        "decimal" => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
        "double" => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
        "float" => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture),
        "char" => text[0],
        "datetime" => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        "datetimeoffset" => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        "date" => DateOnly.ParseExact(text, "O", CultureInfo.InvariantCulture),
        "time" => TimeOnly.ParseExact(text, "O", CultureInfo.InvariantCulture),
        "timespan" => TimeSpan.ParseExact(text, "c", CultureInfo.InvariantCulture),
        "guid" => Guid.Parse(text),
        _ => throw new JsonException($"Unknown checkpoint type {tag}")
    };

    private static void Tagged(Utf8JsonWriter writer, string tag, Action value)
    {
        writer.WriteStartObject();
        writer.WriteString(Tag, tag);
        writer.WritePropertyName(Value);
        value();
        writer.WriteEndObject();
    }

    private void Items(Utf8JsonWriter writer, IEnumerable<object?> items, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in items)
            Write(writer, item, options);
        writer.WriteEndArray();
    }

    private void Map(Utf8JsonWriter writer, IDictionary<string, object?> map, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (key, item) in map)
        {
            writer.WritePropertyName(key);
            Write(writer, item, options);
        }
        writer.WriteEndObject();
    }

    private List<object?> ReadList(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var list = new List<object?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            list.Add(Read(ref reader, typeof(object), options));
        return list;
    }

    private Dictionary<string, object?> ReadMap(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var map = new Dictionary<string, object?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!;
            reader.Read();
            map[key] = Read(ref reader, typeof(object), options);
        }
        return map;
    }
}
