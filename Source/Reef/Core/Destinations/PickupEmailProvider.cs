using MimeKit;
using Reef.Helpers;

namespace Reef.Core.Destinations;

public sealed class PickupEmailProvider : IEmailProvider
{
    private static string DirectoryPath => Path.Combine(ExportRoot.Path, "mail");

    public async Task<(bool Success, string? FinalPath, string? ErrorMessage)> SendEmailAsync(
        MimeMessage message, EmailDestinationConfiguration config)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = Path.Combine(DirectoryPath, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.eml");
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await message.WriteToAsync(stream);
            return (true, path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, null, ex.Message);
        }
    }

    public Task<string?> VerifyAsync(EmailDestinationConfiguration config, CancellationToken ct)
    {
        Directory.CreateDirectory(DirectoryPath);
        using var probe = new FileStream(Path.Combine(DirectoryPath, Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        return Task.FromResult<string?>(null);
    }
}
