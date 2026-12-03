using Microsoft.Extensions.Logging;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.Security;

/// <summary>
/// The registered <see cref="ICredentialStore"/>: picks the platform store on first use instead of
/// at startup (#192). On Linux that choice is a D-Bus round-trip to the Secret Service, which can
/// be slow or hang, and only mailbox features need it, so it must not hold up opening the app.
/// </summary>
/// <remarks>
/// The choice is made once and kept for the session, like the startup probe it replaces: a
/// keyring daemon that starts later is picked up after a restart. If the platform store cannot
/// be reached in time, every call fails with <see cref="Error.ProviderUnavailable"/>, as
/// <see cref="NullCredentialStore"/> does.
/// </remarks>
public sealed class LazyCredentialStore : ICredentialStore
{
    /// <summary>How long the first credential call waits for the platform store.</summary>
    internal static readonly TimeSpan SelectionTimeout = TimeSpan.FromSeconds(5);

    private readonly Lazy<Task<ICredentialStore>> _store;

    public LazyCredentialStore(ILogger<LazyCredentialStore> logger)
        : this(CredentialStoreFactory.CreateAsync, SelectionTimeout, logger)
    {
    }

    internal LazyCredentialStore(
        Func<Task<Result<(ICredentialStore Store, ProviderInfo Info), Error>>> createStore,
        TimeSpan timeout,
        ILogger logger)
    {
        _store = new Lazy<Task<ICredentialStore>>(
            () => SelectAsync(createStore, timeout, logger),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public async Task<Result<VoidResult, Error>> SaveCredentialAsync(
        string key, string secret, CancellationToken ct = default)
    {
        var store = await _store.Value.WaitAsync(ct).ConfigureAwait(false);
        return await store.SaveCredentialAsync(key, secret, ct).ConfigureAwait(false);
    }

    public async Task<Result<string, Error>> GetCredentialAsync(
        string key, CancellationToken ct = default)
    {
        var store = await _store.Value.WaitAsync(ct).ConfigureAwait(false);
        return await store.GetCredentialAsync(key, ct).ConfigureAwait(false);
    }

    public async Task<Result<VoidResult, Error>> DeleteCredentialAsync(
        string key, CancellationToken ct = default)
    {
        var store = await _store.Value.WaitAsync(ct).ConfigureAwait(false);
        return await store.DeleteCredentialAsync(key, ct).ConfigureAwait(false);
    }

    private static async Task<ICredentialStore> SelectAsync(
        Func<Task<Result<(ICredentialStore Store, ProviderInfo Info), Error>>> createStore,
        TimeSpan timeout,
        ILogger logger)
    {
        Result<(ICredentialStore Store, ProviderInfo Info), Error> result;
        try
        {
            // Task.Run: the connect may do blocking work before its first await, and the first
            // caller can be on the UI thread. A connect that misses the timeout is left to finish
            // or fail on its own; its result is ignored.
            result = await Task.Run(createStore).WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            logger.CredentialStoreSelectionTimedOut((int)timeout.TotalSeconds);
            return new NullCredentialStore(Error.ProviderUnavailable(
                $"The platform credential store did not respond within {(int)timeout.TotalSeconds} seconds."));
        }

        if (result.IsSuccess)
        {
            logger.CredentialStoreSelected(result.Value.Info.ProviderName);
            return result.Value.Store;
        }

        // Code only: the message can embed environment details from the platform exception.
        logger.CredentialStoreUnavailable(result.Error.Code);
        return new NullCredentialStore(result.Error);
    }
}
