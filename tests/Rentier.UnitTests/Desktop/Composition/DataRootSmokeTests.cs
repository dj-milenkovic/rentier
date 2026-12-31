using System.Diagnostics;
using System.Reflection;
using FluentAssertions;
using Rentier.Desktop.Composition;
using Xunit;

namespace Rentier.UnitTests.Desktop.Composition;

/// <summary>
/// Unit bucket on purpose: runs the built Desktop app with <c>--smoke-test</c> against a temp
/// HOME on Linux only (elsewhere the data folder does not follow HOME).
/// Never touches the real data folder: HOME is always a fresh temp path, never empty.
/// </summary>
public sealed class DataRootSmokeTests(DataRootSmokeTests.SmokeRuns runs) : IClassFixture<DataRootSmokeTests.SmokeRuns>
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static void RequireLinux() =>
        Assert.SkipUnless(OperatingSystem.IsLinux(), "LocalApplicationData follows HOME/XDG_DATA_HOME only on Linux.");

    [Fact]
    public void SmokeTest_EmptyHome_ExitsZero()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        runs.Healthy.ExitCode.Should().Be(0, runs.Healthy.Stderr);
    }

    [Fact]
    public void SmokeTest_EmptyHome_CreatesSmokeDatabaseUnderHome()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        File.Exists(Path.Combine(runs.Healthy.Home, ".local", "share", "Rentier", "rentier-smoke.db")).Should().BeTrue();
    }

    [Fact]
    public void SmokeTest_EmptyHome_LeavesWorkingDirectoryEmpty()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        Directory.EnumerateFileSystemEntries(runs.Healthy.WorkingDirectory).Should().BeEmpty();
    }

    [Fact]
    public void SmokeTest_EmptyHome_CreatesDataFolderOwnerOnly()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        File.GetUnixFileMode(Path.Combine(runs.Healthy.Home, ".local", "share", "Rentier")).Should().Be(OwnerOnly);
    }

    [Fact]
    public void SmokeTest_HomeIsAFile_ExitsOne()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        runs.Unresolvable.ExitCode.Should().Be(1, runs.Unresolvable.Stderr);
    }

    [Fact]
    public void SmokeTest_HomeIsAFile_ReportsDataFolderUnavailable()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        runs.Unresolvable.Stderr.Should().Contain("[SMOKE] FAILED: " + AppPaths.RootDirectoryUnavailableMessage);
    }

    [Fact]
    public void SmokeTest_HomeIsAFile_LeavesWorkingDirectoryEmpty()
    {
        RequireLinux();
        if (!OperatingSystem.IsLinux()) return;

        Directory.EnumerateFileSystemEntries(runs.Unresolvable.WorkingDirectory).Should().BeEmpty();
    }

    public sealed record SmokeRun(string Home, string WorkingDirectory, int ExitCode, string Stderr);

    public sealed class SmokeRuns : IAsyncLifetime
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

        private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("rentier-dataroot-tests-");

        public SmokeRun Healthy { get; private set; } = null!;

        public SmokeRun Unresolvable { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            if (!OperatingSystem.IsLinux())
                return;

            var healthyHome = Directory.CreateDirectory(Path.Combine(_temp.FullName, "home")).FullName;
            var fileHome = Path.Combine(_temp.FullName, "home-file");
            await File.WriteAllTextAsync(fileHome, string.Empty);

            var runs = await Task.WhenAll(Run("healthy", healthyHome), Run("unresolvable", fileHome));
            Healthy = runs[0];
            Unresolvable = runs[1];
        }

        public ValueTask DisposeAsync()
        {
            _temp.Delete(recursive: true);
            return ValueTask.CompletedTask;
        }

        private async Task<SmokeRun> Run(string name, string home)
        {
            var workingDirectory = Directory.CreateDirectory(Path.Combine(_temp.FullName, "cwd-" + name)).FullName;
            var startInfo = new ProcessStartInfo(
                Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = workingDirectory,
            };
            startInfo.ArgumentList.Add(DesktopDll());
            startInfo.ArgumentList.Add("--smoke-test");
            startInfo.Environment["HOME"] = home;
            startInfo.Environment.Remove("XDG_DATA_HOME");

            using var process = Process.Start(startInfo)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(Timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }

            await stdout;
            return new SmokeRun(home, workingDirectory, process.ExitCode, await stderr);
        }

        private static string DesktopDll()
        {
            var configuration = typeof(SmokeRuns).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
            var tfm = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)).Name;
            var dll = RepositoryFiles.Path($"src/Rentier.Desktop/bin/{configuration}/{tfm}/Rentier.Desktop.dll");
            return File.Exists(dll) ? dll : throw new FileNotFoundException($"Build src/Rentier.Desktop first: {dll} not found");
        }
    }
}
