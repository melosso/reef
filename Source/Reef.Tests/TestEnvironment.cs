using System.Runtime.CompilerServices;

namespace Reef.Tests;

internal static class TestEnvironment
{
    // Reef reads the key once per process, so it must be set before the first test
    [ModuleInitializer]
    internal static void SetEncryptionKey() =>
        Environment.SetEnvironmentVariable("ENCRYPTION_KEY", "ReefApiTestsEncryptionKey0123456789");
}
