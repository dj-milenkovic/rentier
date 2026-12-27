using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Infrastructure.Security;

namespace Rentier.Infrastructure.Tests.Security;

/// <summary>
/// Runtime skip guards for tests that need a real OS credential store. Each guard throws
/// the xUnit skip exception, so an unmet precondition is reported as Skipped, never Passed.
/// </summary>
internal static class CredentialStoreSkip
{
    public static void RequireWindows()
        => Assert.SkipUnless(OperatingSystem.IsWindows(), "Requires Windows (Credential Manager).");

    public static void RequireMacOs()
        => Assert.SkipUnless(OperatingSystem.IsMacOS(), "Requires macOS (Keychain).");

    public static void RequireLinux()
        => Assert.SkipUnless(OperatingSystem.IsLinux(), "Requires Linux.");

    public static async Task<Result<(ICredentialStore Store, ProviderInfo Info), Error>> RequireLinuxFactoryResultAsync()
    {
        RequireLinux();
        return await CredentialStoreFactory.CreateAsync();
    }

    public static async Task<LinuxCredentialStore> RequireLinuxStoreAsync()
    {
        var result = await RequireLinuxFactoryResultAsync();
        Assert.SkipUnless(result.IsSuccess, "Requires a running Linux Secret Service daemon.");
        Assert.SkipUnless(result.Value.Store is LinuxCredentialStore, "The credential store factory did not select the Linux Secret Service store.");
        return (LinuxCredentialStore)result.Value.Store;
    }
}
