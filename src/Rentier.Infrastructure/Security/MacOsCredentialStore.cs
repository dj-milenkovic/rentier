using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Text;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;

namespace Rentier.Infrastructure.Security;

[SupportedOSPlatform("osx")]
[ExcludeFromCodeCoverage]
public sealed class MacOsCredentialStore : ICredentialStore
{
    private const string SecurityBinary = "security";
    private const string AccountName = "Rentier";
    // macOS security CLI exit code for "item not found"
    private const int ExitCodeNotFound = 44;

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public Task<Result<VoidResult, Error>> SaveCredentialAsync(
        string key, string secret, CancellationToken ct = default)
    {
        return Task.Run<Result<VoidResult, Error>>(async () =>
        {
            var command = MacOsSecurityProtocol.BuildAddCommandLine(AccountName, key, secret);
            if (!command.IsSuccess)
                return Result<VoidResult, Error>.Failure(command.Error);

            var (exitCode, _, _) = await RunSecurityAsync(["-i"], stdinInput: command.Value);
            if (exitCode != 0)
                return Result<VoidResult, Error>.Failure(
                    Error.CredentialWriteFailed($"security -i failed (exit {exitCode})."));

            var stored = await ReadAsync(key);
            return stored.IsSuccess && string.Equals(stored.Value, secret, StringComparison.Ordinal)
                ? Result<VoidResult, Error>.Success(VoidResult.Value)
                : Result<VoidResult, Error>.Failure(
                    Error.CredentialWriteFailed("Stored credential could not be verified after writing."));
        }, ct);
    }

    public Task<Result<string, Error>> GetCredentialAsync(
        string key, CancellationToken ct = default)
    {
        return Task.Run(() => ReadAsync(key), ct);
    }

    private static async Task<Result<string, Error>> ReadAsync(string key)
    {
        var (exitCode, _, stderr) = await RunSecurityAsync(
            ["find-generic-password", "-a", AccountName, "-s", key, "-g"]);

        if (exitCode == 0)
        {
            var parsed = MacOsSecurityProtocol.ParsePassword(stderr);
            return parsed.IsSuccess && parsed.Value.Length == 0
                ? Result<string, Error>.Failure(Error.CredentialNotFound(key))
                : parsed;
        }

        if (exitCode == ExitCodeNotFound)
            return Result<string, Error>.Failure(Error.CredentialNotFound(key));

        return Result<string, Error>.Failure(
            Error.CredentialReadFailed($"security find-generic-password failed (exit {exitCode})."));
    }

    public Task<Result<VoidResult, Error>> DeleteCredentialAsync(
        string key, CancellationToken ct = default)
    {
        return Task.Run<Result<VoidResult, Error>>(async () =>
        {
            var (exitCode, _, stderr) = await RunSecurityAsync(
                ["delete-generic-password", "-a", AccountName, "-s", key]);

            if (exitCode == 0 || exitCode == ExitCodeNotFound)
                return Result<VoidResult, Error>.Success(VoidResult.Value);

            return Result<VoidResult, Error>.Failure(
                Error.CredentialDeleteFailed(
                    $"security delete-generic-password failed (exit {exitCode}): {stderr.Trim()}"));
        }, ct);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunSecurityAsync(
        string[] args, string? stdinInput = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = SecurityBinary,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdinInput is not null,
            StandardInputEncoding = stdinInput is null ? null : Utf8NoBom,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            startInfo.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        if (stdinInput is not null)
        {
            await process.StandardInput.WriteLineAsync(stdinInput);
            process.StandardInput.Close();
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync();

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}
