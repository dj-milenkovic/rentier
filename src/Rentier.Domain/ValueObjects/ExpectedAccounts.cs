using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;

namespace Rentier.Domain.ValueObjects;

/// <summary>
/// The IBKR accounts whose statements an importer accepts. With no accounts nothing is checked;
/// otherwise a statement must name at least one account and only expected ones.
/// </summary>
public sealed class ExpectedAccounts
{
    public const int MAX_ACCOUNTS = 10;

    private const char CANONICAL_SEPARATOR = ',';
    private static readonly char[] SEPARATORS = [CANONICAL_SEPARATOR, ';', ' ', '\t', '\r', '\n'];

    public IReadOnlyList<BrokerAccountId> Accounts { get; }

    public bool IsPinned => Accounts.Count > 0;

    private ExpectedAccounts(IReadOnlyList<BrokerAccountId> accounts) => Accounts = accounts;

    /// <summary>Checks a user-entered list. Returns null when <see cref="Parse"/> would accept it.</summary>
    public static ExpectedAccountsProblem? Validate(string? text) => Read(text).Problem;

    /// <summary>
    /// Reads ids separated by commas, semicolons or white space, dropping duplicates and keeping
    /// first-seen order. Only blank text means no expected accounts; separators alone are invalid, so
    /// they cannot turn the check off.
    /// </summary>
    /// <exception cref="DomainException">
    /// An entry is not an account id, or there are more than <see cref="MAX_ACCOUNTS"/> distinct
    /// ids. The message never repeats the input.
    /// </exception>
    public static ExpectedAccounts Parse(string? text)
    {
        var (accounts, problem) = Read(text);
        return problem is { } found
            ? throw new DomainException(Describe(found))
            : new ExpectedAccounts(accounts);
    }

    /// <summary>The fixed text for <paramref name="problem"/>; it never contains an account id.</summary>
    public static string Describe(ExpectedAccountsProblem problem) => problem switch
    {
        ExpectedAccountsProblem.InvalidId =>
            "Each expected IBKR account must be U, F, DU, DF or D followed by 6 to 9 digits, or by asterisks and the last 4 to 8 digits (e.g. U1234567 or U***4567)",
        ExpectedAccountsProblem.TooMany => "At most 10 expected IBKR accounts can be set",
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    /// <summary>
    /// Compares the accounts a statement names with the expected ones, as
    /// <see cref="BrokerAccountId.Matches"/> does. An entry that is not an account id counts as unreadable.
    /// </summary>
    /// <param name="statementAccountIds">The account ids read from the statement.</param>
    /// <param name="hasUnreadableAccount">
    /// Whether the statement also names an account that could not be read, which no list can expect.
    /// </param>
    public AccountCheck Check(IReadOnlyCollection<string> statementAccountIds, bool hasUnreadableAccount)
    {
        ArgumentNullException.ThrowIfNull(statementAccountIds);

        if (!IsPinned)
            return AccountCheck.NotPinned;

        var readable = ReadableIn(statementAccountIds);
        if (readable.Count == 0)
            return AccountCheck.Missing;
        if (hasUnreadableAccount || readable.Count < statementAccountIds.Count)
            return AccountCheck.Mismatch;
        return readable.All(IsExpected) ? AccountCheck.Accepted : AccountCheck.Mismatch;
    }

    /// <summary>The canonical text: comma-separated ids, or empty when there are none.</summary>
    public override string ToString() => string.Join(CANONICAL_SEPARATOR, Accounts.Select(a => a.Value));

    private static List<BrokerAccountId> ReadableIn(IEnumerable<string> statementAccountIds)
        => statementAccountIds
            .Select(text => BrokerAccountId.TryParse(text, out var id) ? id : null)
            .OfType<BrokerAccountId>()
            .ToList();

    private bool IsExpected(BrokerAccountId statementAccount) => Accounts.Any(a => a.Matches(statementAccount));

    private static (IReadOnlyList<BrokerAccountId> Accounts, ExpectedAccountsProblem? Problem) Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return ([], null);

        var entries = text.Split(SEPARATORS, StringSplitOptions.RemoveEmptyEntries);
        if (entries.Length == 0)
            return ([], ExpectedAccountsProblem.InvalidId);

        var accounts = new List<BrokerAccountId>();
        foreach (var entry in entries)
        {
            if (!BrokerAccountId.TryParse(entry, out var id))
                return ([], ExpectedAccountsProblem.InvalidId);
            if (accounts.Contains(id))
                continue;
            if (accounts.Count == MAX_ACCOUNTS)
                return ([], ExpectedAccountsProblem.TooMany);
            accounts.Add(id);
        }

        return (accounts.AsReadOnly(), null);
    }
}
