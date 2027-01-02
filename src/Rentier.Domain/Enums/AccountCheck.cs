namespace Rentier.Domain.Enums;

/// <summary>How the accounts a statement names compare with the accounts an importer expects.</summary>
public enum AccountCheck
{
    /// <summary>The importer expects no particular account, so nothing was compared.</summary>
    NotPinned,

    /// <summary>The statement names at least one account, and every one could be read and is expected.</summary>
    Accepted,

    /// <summary>The importer expects an account but none could be read from the statement.</summary>
    Missing,

    /// <summary>An account could be read, but not every one is expected and readable.</summary>
    Mismatch
}
