using System.Text;

namespace Rentier.CommentLint;

internal sealed record SourceFile(string Text, bool HasBom);

/// <summary>
/// Reads and writes C# files as UTF-8 and keeps the byte-order mark the file had, so a rewrite
/// shows up in a diff only where a comment was removed.
/// </summary>
internal static class FileText
{
    private static readonly byte[] Bom = Encoding.UTF8.GetPreamble();

    public static SourceFile Decode(byte[] bytes)
    {
        var hasBom = bytes.AsSpan().StartsWith(Bom);
        return new SourceFile(new UTF8Encoding(false).GetString(bytes, hasBom ? Bom.Length : 0, bytes.Length - (hasBom ? Bom.Length : 0)), hasBom);
    }

    public static async Task<SourceFile> ReadAsync(string path, CancellationToken cancellationToken) =>
        Decode(await File.ReadAllBytesAsync(path, cancellationToken));

    public static Task WriteAsync(string path, string text, bool hasBom, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(path, text, new UTF8Encoding(hasBom), cancellationToken);
}
