using FluentAssertions;
using Rentier.Desktop.Services;
using Xunit;

namespace Rentier.UnitTests.Desktop.Services;

public sealed class StrayDataFolderTests : IDisposable
{
    private readonly string _workingDirectory = Directory.CreateTempSubdirectory("rentier-stray-").FullName;

    private string Candidate => Path.Combine(_workingDirectory, "Rentier");

    private string DataDirectory => Path.Combine(_workingDirectory, "data", "Rentier");

    public void Dispose() => Directory.Delete(_workingDirectory, recursive: true);

    private void CreateFile(string name)
    {
        Directory.CreateDirectory(Candidate);
        File.WriteAllText(Path.Combine(Candidate, name), string.Empty);
    }

    [Fact]
    public void Find_DatabaseInWorkingDirectory_ReturnsBothPaths()
    {
        CreateFile("rentier.db");

        StrayDataFolder.Find(_workingDirectory, DataDirectory)
            .Should().Be(new StrayDataFolder(Candidate, DataDirectory));
    }

    [Fact]
    public void Find_NoFolder_ReturnsNone() =>
        StrayDataFolder.Find(_workingDirectory, DataDirectory).Should().Be(StrayDataFolder.None);

    [Fact]
    public void Find_FolderWithoutDatabase_ReturnsNone()
    {
        CreateFile("notes.txt");

        StrayDataFolder.Find(_workingDirectory, DataDirectory).Should().Be(StrayDataFolder.None);
    }

    [Fact]
    public void Find_StartedFromParentOfDataFolder_ReturnsNone()
    {
        CreateFile("rentier.db");

        StrayDataFolder.Find(_workingDirectory, Candidate).Should().Be(StrayDataFolder.None);
    }
}
