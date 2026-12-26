namespace Reef.Core.Messaging.Models;

public sealed record MessageSource(string Name, string Group, bool FromStart);
