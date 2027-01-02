using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Common;

/// <summary>Validation of an importer's user-entered expected IBKR accounts, when it is saved.</summary>
public static class ExpectedAccountsInput
{
    /// <summary>
    /// Returns <c>null</c> when valid, otherwise a validation error whose message never repeats
    /// the input.
    /// </summary>
    public static Error? Validate(string? text)
        => ExpectedAccounts.Validate(text) is { } problem
            ? new Error(CodeOf(problem), ExpectedAccounts.Describe(problem))
            : null;

    private static string CodeOf(ExpectedAccountsProblem problem) => problem switch
    {
        ExpectedAccountsProblem.InvalidId => ErrorCodes.IMPORTER_VALIDATION_INVALID_ACCOUNT_ID,
        ExpectedAccountsProblem.TooMany => ErrorCodes.IMPORTER_VALIDATION_TOO_MANY_ACCOUNTS,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };
}
