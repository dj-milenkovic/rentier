namespace Rentier.Domain.Enums;

/// <summary>Why a user-entered list of expected broker accounts is not valid.</summary>
public enum ExpectedAccountsProblem
{
    InvalidId,
    TooMany
}
