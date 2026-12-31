using System.Diagnostics;
using System.Runtime.Versioning;
using FluentAssertions;
using Rentier.Infrastructure.Security;

namespace Rentier.Infrastructure.Tests.Security;

[Trait("Category", "Integration")]
[SupportedOSPlatform("osx")]
public class MacOsCredentialStoreTests
{
    private const int TimeoutMs = 30_000;

    private static string MakeTestKey() => $"Rentier/Test/{Guid.NewGuid()}/password";

    [Fact(Timeout = TimeoutMs)]
    public async Task SaveAndGet_RoundTrip_ReturnsSameSecret()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
        var key = MakeTestKey();
        const string secret = "macos-secret-value";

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

    [Theory(Timeout = TimeoutMs)]
    [InlineData("pässwörd-šđčćž-日本語")]
    [InlineData("two words  and \"quotes\" \\ back\\slash")]
    [InlineData("  leading and trailing whitespace  ")]
    [InlineData("pa\"ss word")]
    public async Task SaveAndGet_SpecialCharacters_ReturnsSameSecret(string secret)
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
        var key = MakeTestKey();

        try
        {
            var saveResult = await store.SaveCredentialAsync(key, secret, TestContext.Current.CancellationToken);
            saveResult.IsSuccess.Should().BeTrue();

            var getResult = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);
            getResult.Value.Should().Be(secret);
        }
        finally
        {
            await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
        }
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Save_KeyWithQuote_ReturnsWriteFailed()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();

        var result = await store.SaveCredentialAsync("bad\"key", "secret", TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("CREDENTIAL_WRITE_FAILED");
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Save_Overwrites_ExistingCredential()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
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
    public async Task GetThenSave_EmptyExistingItem_ReportsNotFoundThenStoresSecret()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
        var key = MakeTestKey();

        try
        {
            await AddEmptyItemAsync(key, TestContext.Current.CancellationToken);

            var emptyResult = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);
            emptyResult.IsSuccess.Should().BeFalse();
            emptyResult.Error.Code.Should().Be("CREDENTIAL_NOT_FOUND");

            var saveResult = await store.SaveCredentialAsync(key, "replacement", TestContext.Current.CancellationToken);
            saveResult.IsSuccess.Should().BeTrue();

            var getResult = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);
            getResult.Value.Should().Be("replacement");
        }
        finally
        {
            await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);
        }
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Get_AbsentKey_ReturnsCredentialNotFound()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
        var key = MakeTestKey();

        var result = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("CREDENTIAL_NOT_FOUND");
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Delete_ExistingCredential_RemovesIt()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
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
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
        var key = MakeTestKey();

        var result = await store.DeleteCredentialAsync(key, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact(Timeout = TimeoutMs)]
    public async Task Get_AbsentKey_ReturnsFailureWithMessage()
    {
        CredentialStoreSkip.RequireMacOs();

        var store = new MacOsCredentialStore();
        var key = MakeTestKey();

        var result = await store.GetCredentialAsync(key, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Message.Should().NotBeNullOrWhiteSpace();
    }

    private static async Task AddEmptyItemAsync(string key, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo("security")
        {
            ArgumentList = { "add-generic-password", "-a", "Rentier", "-s", key, "-w", "" }
        };

        using var process = Process.Start(startInfo)!;
        await process.WaitForExitAsync(ct);
        process.ExitCode.Should().Be(0);
    }
}
