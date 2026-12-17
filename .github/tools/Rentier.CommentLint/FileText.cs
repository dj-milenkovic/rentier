using System.Text;

namespace Rentier.CommentLint;

internal sealed class InvalidSourceException(string message) : Exception(message);

internal sealed record SourceFile(string Text, bool HasBom);

/// <summary>
/// Reads and writes C# files as strict UTF-8 and keeps the byte-order mark the file had, so a rewrite
/// shows up in a diff only where a comment was removed. Bytes that are not valid UTF-8 are refused:
/// a lossy decode would let a changed string literal pass for the same code.
/// </summary>
internal static class FileText
{
    private static readonly byte[] Bom = Encoding.UTF8.GetPreamble();
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static SourceFile Decode(byte[] bytes, string displayName)
    {
        var hasBom = bytes.AsSpan().StartsWith(Bom);
        var start = hasBom ? Bom.Length : 0;
        try
        {
            return new SourceFile(Strict.GetString(bytes, start, bytes.Length - start), hasBom);
        }
        catch (DecoderFallbackException e)
        {
            throw new InvalidSourceException($"{displayName} is not valid UTF-8 ({e.Message}).");
        }
    }

    public static async Task<SourceFile> ReadAsync(string path, string displayName, CancellationToken cancellationToken) =>
        Decode(await File.ReadAllBytesAsync(path, cancellationToken), displayName);

    public static Task WriteAsync(string path, string text, bool hasBom, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(path, text, new UTF8Encoding(hasBom), cancellationToken);
}
