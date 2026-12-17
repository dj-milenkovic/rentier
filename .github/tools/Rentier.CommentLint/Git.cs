using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Rentier.CommentLint;

internal sealed class GitException(string message) : Exception(message);

internal sealed record GitResult(int ExitCode, byte[] Output, string Error);

internal static class Git
{
    public static async Task<GitResult> RunAsync(string workingDirectory, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new GitException("git could not be started.");
        }
        catch (Win32Exception e)
        {
            throw new GitException($"git could not be started: {e.Message}");
        }

        using (process)
        {
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            using var output = new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return new GitResult(process.ExitCode, output.ToArray(), await error);
        }
    }

    public static async Task<string> ShowTopLevelAsync(string directory, CancellationToken cancellationToken)
    {
        var result = await RunAsync(directory, ["rev-parse", "--show-toplevel"], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitException($"{directory} is not inside a git work tree.");
        }

        return Encoding.UTF8.GetString(result.Output).Trim();
    }

    public static async Task<byte[]> OutputAsync(string workingDirectory, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToList();
        var result = await RunAsync(workingDirectory, args, cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitException($"git {string.Join(' ', args)} failed ({result.ExitCode}): {result.Error.Trim()}");
        }

        return result.Output;
    }
}
