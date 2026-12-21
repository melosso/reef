namespace Reef.Core.Nodes.Models;

// A filled column wins when there is no mode key
public record NodeFieldPair(string ColumnKey, string? ModeKey = null);
