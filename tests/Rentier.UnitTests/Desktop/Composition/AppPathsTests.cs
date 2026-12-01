using Xunit;
using FluentAssertions;
using Rentier.Desktop.Composition;

namespace Rentier.UnitTests.Desktop.Composition;

/// <summary>
/// Unit bucket on purpose: fast, touches only a private temp folder, and runs on the whole
/// Windows/macOS/Linux CI matrix. Never touches the real data folder.
/// </summary>
public sealed class AppPathsTests : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly DirectoryInfo _parent = Directory.CreateTempSubdirectory("rentier-apppaths-tests-");

    private string NewPath() => Path.Combine(_parent.FullName, "Rentier");

    [Fact]
    public void EnsurePrivateDirectory_MissingDirectory_CreatesDirectory()
    {
        var path = NewPath();

        AppPaths.EnsurePrivateDirectory(path);

        Directory.Exists(path).Should().BeTrue();
    }

    [Fact]
    public void EnsurePrivateDirectory_Succeeds_ReturnsTrue()
    {
        AppPaths.EnsurePrivateDirectory(NewPath()).Should().BeTrue();
    }

    [Fact]
    public void EnsurePrivateDirectory_ExistingDirectoryWithFiles_KeepsFiles()
    {
        var path = NewPath();
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, "rentier.db");
        File.WriteAllText(file, "data");

        AppPaths.EnsurePrivateDirectory(path);

        File.ReadAllText(file).Should().Be("data");
    }

    [Fact]
    public void EnsurePrivateDirectory_MissingDirectory_CreatesItOwnerOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not apply on Windows.");
        if (OperatingSystem.IsWindows()) return;
        var path = NewPath();

        AppPaths.EnsurePrivateDirectory(path);

        File.GetUnixFileMode(path).Should().Be(OwnerOnly);
    }

    [Fact]
    public void EnsurePrivateDirectory_ExistingWorldReadableDirectory_TightensToOwnerOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not apply on Windows.");
        if (OperatingSystem.IsWindows()) return;
        var path = NewPath();
        Directory.CreateDirectory(path);
        File.SetUnixFileMode(path, OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        AppPaths.EnsurePrivateDirectory(path);

        File.GetUnixFileMode(path).Should().Be(OwnerOnly);
    }

    [Fact]
    public void EnsurePrivateDirectory_WindowsAcls_CreatesDirectoryAndReturnsTrue()
    {
        var path = NewPath();

        var result = AppPaths.EnsurePrivateDirectory(path, useWindowsAcls: true);

        result.Should().BeTrue();
        Directory.Exists(path).Should().BeTrue();
    }

    [Fact]
    public void TryRestrictToOwner_SetterSucceeds_AppliesOwnerOnlyAndReturnsTrue()
    {
        string? appliedPath = null;
        UnixFileMode? appliedMode = null;

        var result = AppPaths.TryRestrictToOwner("/data/Rentier", (p, m) => { appliedPath = p; appliedMode = m; });

        result.Should().BeTrue();
        appliedPath.Should().Be("/data/Rentier");
        appliedMode.Should().Be(OwnerOnly);
    }

    [Fact]
    public void TryRestrictToOwner_SetterThrowsIOException_ReturnsFalse()
    {
        AppPaths.TryRestrictToOwner("/data/Rentier", (_, _) => throw new IOException("exFAT"))
            .Should().BeFalse();
    }

    [Fact]
    public void TryRestrictToOwner_SetterThrowsUnauthorizedAccess_ReturnsFalse()
    {
        AppPaths.TryRestrictToOwner("/data/Rentier", (_, _) => throw new UnauthorizedAccessException("not owner"))
            .Should().BeFalse();
    }

    [Fact]
    public void TryRestrictToOwner_SetterThrowsUnexpectedException_Propagates()
    {
        var act = () => AppPaths.TryRestrictToOwner("/data/Rentier", (_, _) => throw new InvalidOperationException());

        act.Should().Throw<InvalidOperationException>();
    }

    public void Dispose()
    {
        try { _parent.Delete(recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best-effort */ }
    }
}
