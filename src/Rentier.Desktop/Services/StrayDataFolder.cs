namespace Rentier.Desktop.Services;

/// <summary>
/// Data left in a relative <c>Rentier/</c> folder by versions affected by issue #326. Temporary:
/// see ADR 0009 for when to remove it.
/// </summary>
/// <param name="StrayPath">The old folder, or null when there is none to warn about.</param>
/// <param name="DataPath">The folder the app uses now, or null when there is no old folder.</param>
public sealed record StrayDataFolder(string? StrayPath, string? DataPath)
{
    public static StrayDataFolder None { get; } = new(null, null);

    /// <summary>
    /// Looks for a database in <c>Rentier/</c> under <paramref name="workingDirectory"/>. Only reads;
    /// returns <see cref="None"/> when there is none or when that folder is <paramref name="dataDirectory"/>.
    /// </summary>
    public static StrayDataFolder Find(string workingDirectory, string dataDirectory)
    {
        var candidate = Path.GetFullPath(Path.Combine(workingDirectory, "Rentier"));
        var isStray = !string.Equals(candidate, Path.GetFullPath(dataDirectory), StringComparison.Ordinal)
            && File.Exists(Path.Combine(candidate, "rentier.db"));

        return isStray ? new StrayDataFolder(candidate, dataDirectory) : None;
    }
}
