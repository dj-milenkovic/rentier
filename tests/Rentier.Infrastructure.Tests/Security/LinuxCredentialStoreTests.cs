using System.Runtime.Versioning;
using FluentAssertions;
using Rentier.Infrastructure.Security;

namespace Rentier.Infrastructure.Tests.Security;

[Trait("Category", "Integration")]
[SupportedOSPlatform("linux")]
public class LinuxCredentialStoreTests
{
    private const int TimeoutMs = 30_000;

    private static string MakeTestKey() => $"Rentier/Test/{Guid.NewGuid()}/password";

    [Fact(Timeout = TimeoutMs)]
    public async Task SaveAndGet_RoundTrip_ReturnsSameSecret()
    {
        var store = await CredentialStoreSkip.RequireLinuxStoreAsync();

        var key = MakeTestKey();
        const string secret = "linux-secret-value";

        try
        {
            var saveResult = await store.SaveCredentialAsync(key, secret, TestContext.Current.CancellationToken);
            saveResult.IsSuccess.Should().BeTrue();

            var getResult = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);
            getResult.IsSuccess.Should().BeTrue();
            getResult.Value.Should().Be(secret);
        }
        finally
        {
            await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
        }
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Save_Overwrites_ExistingCredential()
    {
        var store = await CredentialStoreSkip.RequireLinuxStoreAsync();

        var key = MakeTestKey();

        try
        {
            await store.SaveCredentialAsync(key, "original", TestContext.Current.CancellationToken);
            await store.SaveCredentialAsync(key, "updated", TestContext.Current.CancellationToken);

            var getResult = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);
            getResult.IsSuccess.Should().BeTrue();
            getResult.Value.Should().Be("updated");
        }
        finally
        {
            await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
        }
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Get_AbsentKey_ReturnsCredentialNotFound()
    {
        var store = await CredentialStoreSkip.RequireLinuxStoreAsync();

        var key = MakeTestKey();

        var result = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("CREDENTIAL_NOT_FOUND");
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Delete_ExistingCredential_RemovesIt()
    {
        var store = await CredentialStoreSkip.RequireLinuxStoreAsync();

        var key = MakeTestKey();

        try
        {
            await store.SaveCredentialAsync(key, "to-be-deleted", TestContext.Current.CancellationToken);
            var deleteResult = await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
            deleteResult.IsSuccess.Should().BeTrue();

            var getResult = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);
            getResult.IsSuccess.Should().BeFalse();
            getResult.Error.Code.Should().Be("CREDENTIAL_NOT_FOUND");
        }
        finally
        {
            await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
        }
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Delete_AbsentKey_ReturnsSuccess()
    {
        var store = await CredentialStoreSkip.RequireLinuxStoreAsync();

        var key = MakeTestKey();

        var result = await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
    }
}
