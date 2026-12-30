namespace Reef.Core.Agents.Models;

// Local: runs in the network of the user, with an address the user can change and an optional key
public sealed record ModelEndpoint(string Name, string Host, string Path, bool Local = false);
