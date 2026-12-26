namespace Reef.Core.Messaging.Models;

public sealed record MessageTarget(string Name, string Exchange = "");
