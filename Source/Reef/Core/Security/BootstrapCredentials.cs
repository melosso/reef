using System.Security.AccessControl;
using System.Security.Principal;
using Serilog;

namespace Reef.Core.Security;

public static class BootstrapCredentials
{
    public static string Write(string database, string username, string password)
    {
        var path = database + ".bootstrap";
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var writer = new StreamWriter(CreatePrivate(temporary)))
            {
                writer.WriteLine(username);
                writer.WriteLine(password);
            }
            File.Move(temporary, path, true);
            return path;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static FileStream CreatePrivate(string path)
    {
        if (!OperatingSystem.IsWindows())
            return new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });

        using var identity = WindowsIdentity.GetCurrent();
        var acl = new FileSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            FileSystemRights.FullControl, AccessControlType.Allow));
        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, acl);
    }

    public static void Remove(string database, string username)
    {
        var path = database + ".bootstrap";
        try
        {
            if (File.Exists(path) && string.Equals(File.ReadLines(path).FirstOrDefault(), username, StringComparison.OrdinalIgnoreCase))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Remove the expired bootstrap file at {Path} manually", path);
        }
    }
}
