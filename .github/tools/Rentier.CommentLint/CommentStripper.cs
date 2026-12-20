using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Rentier.CommentLint;

internal sealed record RemovedComment(int Line, CommentPlacement Placement, string Text);

internal sealed record StripResult(string Text, IReadOnlyList<RemovedComment> Removed);

/// <summary>
/// Removes comments from C# source without touching code or string literals. A comment on a
/// line of its own takes the whole line with it; a comment after code is cut back to the code.
/// Blank lines left doubled, or directly inside braces, by a removal are tidied up.
/// </summary>
internal static class CommentStripper
{
    /// <summary>
    /// Removes every inline comment, plus exactly the comment starting on each line in <paramref name="lines"/>.
    /// A <c>//</c> block is removed line by line: every line of it has to be listed.
    /// </summary>
    public static StripResult Strip(string source, bool allInline, IReadOnlySet<int> lines)
    {
        var text = SourceText.From(source);
        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        var targets = new List<TextSpan>();
        var removed = new List<RemovedComment>();

        foreach (var trivia in CommentScanner.CommentTrivia(root))
        {
            var line = text.Lines.GetLineFromPosition(trivia.SpanStart).LineNumber + 1;
            var placement = CommentScanner.Classify(trivia);
            if (!((allInline && placement == CommentPlacement.Inline) || lines.Contains(line)))
            {
                continue;
            }

            removed.Add(new RemovedComment(line, placement, trivia.ToFullString().TrimEnd()));
            targets.Add(trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia) ? trivia.FullSpan : trivia.Span);
        }

        var lineArray = text.Lines.Select(l => text.ToString(l.SpanIncludingLineBreak)).ToList();
        var removeLine = new bool[lineArray.Count];
        foreach (var span in targets.OrderByDescending(s => s.Start))
        {
            var first = text.Lines.GetLineFromPosition(span.Start);
            var last = text.Lines.GetLineFromPosition(Math.Max(span.Start, span.End - 1));
            var before = text.ToString(TextSpan.FromBounds(first.Start, span.Start));
            var after = text.ToString(TextSpan.FromBounds(Math.Min(span.End, last.End), last.End));
            if (string.IsNullOrWhiteSpace(before) && string.IsNullOrWhiteSpace(after))
            {
                for (var i = first.LineNumber; i <= last.LineNumber; i++)
                {
                    removeLine[i] = true;
                }
            }
            else if (first.LineNumber == last.LineNumber)
            {
                var original = lineArray[first.LineNumber];
                var start = span.Start - first.Start;
                var head = original[..start].TrimEnd();
                var tail = original[(span.End - first.Start)..];
                lineArray[first.LineNumber] = string.IsNullOrWhiteSpace(tail.TrimEnd('\r', '\n'))
                    ? head + LineBreak(original)
                    : head + " " + tail.TrimStart();
            }
        }

        TidyBlankLines(lineArray, removeLine);
        return new StripResult(string.Concat(lineArray.Where((_, i) => !removeLine[i])), removed);
    }

    private static void TidyBlankLines(List<string> lines, bool[] removed)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (!removed[i] || (i > 0 && removed[i - 1]))
            {
                continue;
            }

            var end = i;
            while (end + 1 < lines.Count && removed[end + 1])
            {
                end++;
            }

            var prev = PreviousKept(removed, i);
            var next = end + 1 < lines.Count ? end + 1 : -1;
            if (next < 0)
            {
                continue;
            }

            var prevText = prev < 0 ? null : lines[prev].Trim();
            var nextText = lines[next].Trim();
            if (prevText is { Length: 0 } && (nextText.Length == 0 || nextText.StartsWith('}')))
            {
                removed[prev] = true;
            }
            else if (nextText.Length == 0 && (prevText is null || prevText.EndsWith('{')))
            {
                removed[next] = true;
            }
        }
    }

    private static int PreviousKept(bool[] removed, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (!removed[i])
            {
                return i;
            }
        }

        return -1;
    }

    private static string LineBreak(string line) =>
        line.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" : line.EndsWith('\n') ? "\n" : "";
}
