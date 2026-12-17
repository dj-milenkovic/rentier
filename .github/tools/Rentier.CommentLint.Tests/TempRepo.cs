using System.Text;
using Xunit;

namespace Rentier.CommentLint.Tests;

internal sealed class TempRepo : IDisposable
{
    private TempRepo(string root) => Root = root;

    public string Root { get; }

    public static async Task<TempRepo> CreateAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "comment-lint-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var repo = new TempRepo(root);
        await repo.GitAsync("init", "-q");
        return repo;
    }

    public void Write(string relativePath, string text) => WriteBytes(relativePath, new UTF8Encoding(false).GetBytes(text));

    public void WriteBytes(string relativePath, byte[] bytes)
    {
        var full = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    public byte[] ReadBytes(string relativePath) => File.ReadAllBytes(Path.Combine(Root, relativePath));

    public async Task CommitAllAsync()
    {
        await GitAsync("add", "-A");
        await GitAsync("-c", "user.name=test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "base");
    }

    public Task GitAsync(params string[] arguments) => Git.OutputAsync(Root, arguments, TestContext.Current.CancellationToken);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(Root, recursive: true);
    }
}
