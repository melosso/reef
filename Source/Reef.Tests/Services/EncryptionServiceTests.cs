using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Reef.Core.Services;

namespace Reef.Tests.Services;

public class EncryptionServiceTests
{
    private const string Prefix = "0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("short")]
    [InlineData("sleutel-é-ü-sleutel-é-ü-sleutel-é")]
    public void EncryptPrivateKey_AnyKey_RoundTrips(string key) =>
        EncryptionService.DecryptPrivateKey(EncryptionService.EncryptPrivateKey("pem", key), key).Should().Be("pem");

    [Fact]
    public void DecryptPrivateKey_KeyWithTheSameFirst32Characters_Fails()
    {
        var pem = new string('p', 1700);
        var sealedKey = EncryptionService.EncryptPrivateKey(pem, Prefix + "one");
        string? opened = null;
        try { opened = EncryptionService.DecryptPrivateKey(sealedKey, Prefix + "two"); }
        catch (CryptographicException) { }

        opened.Should().NotBe(pem);
    }

    [Fact]
    public void DecryptPrivateKey_FileFromAnOlderVersion_Opens()
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(Prefix);
        var old = Convert.ToBase64String([.. aes.IV, .. aes.EncryptCbc("pem"u8, aes.IV)]);

        EncryptionService.DecryptPrivateKey(old, Prefix + "ignored tail").Should().Be("pem");
    }

    [Fact]
    public void Constructor_FileFromAnOlderVersion_IsRewrittenAndKeepsSecrets()
    {
        var folder = Directory.CreateTempSubdirectory("reef-key").FullName;
        try
        {
            var service = new EncryptionService(folder, exactRoot: true);
            var secret = service.Encrypt("stored secret");
            var path = Path.Combine(service.KeyDirectory, EncryptionService.PrivateKeyFileName);
            var key = Reef.Core.Security.EncryptionKeyLoader.Key;
            var pem = EncryptionService.DecryptPrivateKey(File.ReadAllText(path), key);
            using var aes = Aes.Create();
            aes.Key = Encoding.UTF8.GetBytes(key.PadRight(32)[..32]);
            File.WriteAllText(path, Convert.ToBase64String([.. aes.IV, .. aes.EncryptCbc(Encoding.UTF8.GetBytes(pem), aes.IV)]));

            var upgraded = new EncryptionService(folder, exactRoot: true);

            File.ReadAllText(path).Should().StartWith("HKDF:");
            upgraded.Decrypt(secret).Should().Be("stored secret");
            new EncryptionService(folder, exactRoot: true).Decrypt(secret).Should().Be("stored secret");
            Directory.GetFiles(service.KeyDirectory, "*.tmp").Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Constructor_OnUnix_LimitsTheKeyToTheOwner()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("reef-key").FullName;
        try
        {
            var core = new EncryptionService(folder, exactRoot: true).KeyDirectory;

            File.GetUnixFileMode(core).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.GetUnixFileMode(Path.Combine(core, EncryptionService.PrivateKeyFileName)).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
