namespace Reef.Core.Security;

/// <summary>Masks an email address for log text, keeping the domain and the first and last character of the local part</summary>
public static class EmailLogMask
{
    public static string Mask(string? email) => email?.Split('@') switch
    {
        [var local, var domain] when local.Length > 2 => $"{local[0]}{new string('*', local.Length - 2)}{local[^1]}@{domain}",
        [_, var domain] => $"**@{domain}",
        _ => "***@***"
    };
}
