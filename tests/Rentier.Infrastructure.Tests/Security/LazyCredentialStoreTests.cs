using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Infrastructure.Security;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.Infrastructure.Tests.Security;

/// <summary>
/// #192: the platform credential store is chosen on first use, never at startup, once per session,
/// and a store that fails or does not answer in time turns into ProviderUnavailable results.
/// </summary>
public class LazyCredentialStoreTests
{
    private const string Key = "Rentier/mailbox/1/password";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly ProviderInfo Info = new("Fake", "Test");

    private sealed class CountingFactory(Func<Task<Result<(ICredentialStore Store, ProviderInfo Info), Error>>> create)
    {
        private readonly TaskCompletionSource _called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        /// <summary>Completes once the factory has been invoked (it runs on the thread pool).</summary>
        public Task Called => _called.Task;

        public Task<Result<(ICredentialStore Store, ProviderInfo Info), Error>> CreateAsync()
        {
            Interlocked.Increment(ref _calls);
            _called.TrySetResult();
            return create();
        }
    }

    private static CountingFactory Succeeding(ICredentialStore store) =>
        new(() => Task.FromResult(Result<(ICredentialStore, ProviderInfo), Error>.Success((store, Info))));

    private static LazyCredentialStore MakeSut(CountingFactory factory, TimeSpan? timeout = null) =>
        new(factory.CreateAsync, timeout ?? Timeout, NullLogger.Instance);

    [Fact]
    public void Constructor_Always_DoesNotSelectStore()
    {
        var factory = Succeeding(new FakeCredentialStore());

        _ = MakeSut(factory);

        factory.Calls.Should().Be(0, "choosing the platform store is I/O and must wait for the first credential call");
    }

    [Fact]
    public async Task GetCredentialAsync_ConcurrentFirstCalls_SelectsStoreOnce()
    {
        var factory = Succeeding(new FakeCredentialStore());
        var sut = MakeSut(factory);
        var ct = TestContext.Current.CancellationToken;

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => sut.GetCredentialAsync(Key, ct), ct)));

        factory.Calls.Should().Be(1);
    }

    [Fact]
    public async Task GetCredentialAsync_StoreSelected_DelegatesToSelectedStore()
    {
        var inner = new FakeCredentialStore();
        var ct = TestContext.Current.CancellationToken;
        await inner.SaveCredentialAsync(Key, "secret", ct);
        var sut = MakeSut(Succeeding(inner));

        var result = await sut.GetCredentialAsync(Key, ct);

        result.Value.Should().Be("secret");
    }

    [Fact]
    public async Task SaveCredentialAsync_StoreSelected_WritesToSelectedStore()
    {
        var inner = new FakeCredentialStore();
        var sut = MakeSut(Succeeding(inner));

        await sut.SaveCredentialAsync(Key, "secret", TestContext.Current.CancellationToken);

        inner.StoredKeys.Should().Equal(Key);
    }

    [Fact]
    public async Task DeleteCredentialAsync_StoreSelected_DeletesFromSelectedStore()
    {
        var inner = new FakeCredentialStore();
        var ct = TestContext.Current.CancellationToken;
        await inner.SaveCredentialAsync(Key, "secret", ct);
        var sut = MakeSut(Succeeding(inner));

        await sut.DeleteCredentialAsync(Key, ct);

        inner.StoredKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveCredentialAsync_FactoryFails_ReturnsFactoryError()
    {
        var error = Error.ProviderUnavailable("no Secret Service");
        var sut = MakeSut(new CountingFactory(
            () => Task.FromResult(Result<(ICredentialStore, ProviderInfo), Error>.Failure(error))));

        var result = await sut.SaveCredentialAsync(Key, "secret", TestContext.Current.CancellationToken);

        result.Error.Should().Be(error);
    }

    [Fact]
    public async Task GetCredentialAsync_FactoryNeverAnswers_ReturnsProviderUnavailableAfterTimeout()
    {
        var never = new TaskCompletionSource<Result<(ICredentialStore, ProviderInfo), Error>>();
        var sut = MakeSut(new CountingFactory(() => never.Task), TimeSpan.FromMilliseconds(50));

        var result = await sut.GetCredentialAsync(Key, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(Error.ProviderUnavailable(string.Empty).Code);
    }

    [Fact]
    public async Task GetCredentialAsync_AfterTimeout_DoesNotSelectAgain()
    {
        var never = new TaskCompletionSource<Result<(ICredentialStore, ProviderInfo), Error>>();
        var factory = new CountingFactory(() => never.Task);
        var sut = MakeSut(factory, TimeSpan.FromMilliseconds(50));
        var ct = TestContext.Current.CancellationToken;
        await sut.GetCredentialAsync(Key, ct);

        await sut.GetCredentialAsync(Key, ct);

        // The factory runs via Task.Run, so a busy runner can let the 50 ms timeout fire before it
        // has even started; wait for it to be entered before counting.
        await factory.Called.WaitAsync(TimeSpan.FromSeconds(30), ct);
        factory.Calls.Should().Be(1, "the choice is made once per session, as the startup probe was");
    }
}
