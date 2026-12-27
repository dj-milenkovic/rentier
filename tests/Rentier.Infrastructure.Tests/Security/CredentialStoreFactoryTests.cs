using System.Runtime.Versioning;
using FluentAssertions;
using Rentier.Application.Common;
using Rentier.Infrastructure.Security;
using Xunit;

namespace Rentier.Infrastructure.Tests.Security;

[Trait("Category", "Integration")]
public class CredentialStoreFactoryTests
{
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task CreateAsync_OnWindows_ReturnsWindowsCredentialStore()
    {
        CredentialStoreSkip.RequireWindows();

        var result = await CredentialStoreFactory.CreateAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Store.Should().BeOfType<WindowsCredentialStore>();
        result.Value.Info.ProviderName.Should().Be("Windows Credential Manager");
        result.Value.Info.Platform.Should().Be("Windows");
    }

    [Fact]
    [SupportedOSPlatform("osx")]
    public async Task CreateAsync_OnMacOs_ReturnsMacOsCredentialStore()
    {
        CredentialStoreSkip.RequireMacOs();

        var result = await CredentialStoreFactory.CreateAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Store.Should().BeOfType<MacOsCredentialStore>();
        result.Value.Info.ProviderName.Should().Be("macOS Keychain");
        result.Value.Info.Platform.Should().Be("macOS");
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task CreateAsync_OnLinuxWithDaemon_ReturnsLinuxCredentialStore()
    {
        var result = await CredentialStoreSkip.RequireLinuxFactoryResultAsync();
        Assert.SkipUnless(result.IsSuccess, "Requires a running Linux Secret Service daemon.");

        result.Value.Store.Should().BeOfType<LinuxCredentialStore>();
        result.Value.Info.ProviderName.Should().Be("Linux Secret Service");
        result.Value.Info.Platform.Should().Be("Linux");
    }

    [Fact]
    public async Task CreateAsync_OnLinuxWithoutDaemon_ReturnsProviderUnavailable()
    {
        var result = await CredentialStoreSkip.RequireLinuxFactoryResultAsync();
        Assert.SkipWhen(result.IsSuccess, "Requires a Linux host without a Secret Service daemon.");

        result.Error.Code.Should().Be("PROVIDER_UNAVAILABLE");
        result.Error.Message.Should().Contain("Secret Service");
    }

    [Fact]
    public void ProviderInfo_ToString_ReturnsNameAndPlatform()
    {
        var info = new ProviderInfo("Windows Credential Manager", "Windows");

        info.ToString().Should().Be("Windows Credential Manager (Windows)");
    }

    [Fact]
    public async Task CreateAsync_SuccessResult_ProviderInfoToStringIsCorrect()
    {
        var result = await CredentialStoreFactory.CreateAsync();

        Assert.SkipUnless(result.IsSuccess, "Requires a platform with an available credential store.");

        result.Value.Info.ToString().Should()
            .MatchRegex(@"^.+ \(.+\)$");
    }

    [Fact]
    public void UnsupportedPlatformError_WithOsDescription_ContainsDescription()
    {
        var error = Error.UnsupportedPlatform("FreeBSD 14.0");

        error.Code.Should().Be("UNSUPPORTED_PLATFORM");
        error.Message.Should().Contain("FreeBSD 14.0");
    }
}
