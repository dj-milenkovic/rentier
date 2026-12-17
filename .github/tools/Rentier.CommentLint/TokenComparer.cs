using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Rentier.CommentLint;

internal sealed record TokenDifference(int Line, string? Before, string? After);

/// <summary>
/// Proves a rewrite changed no code: two sources are the same when their token sequences match,
/// where tokens include preprocessor directives and disabled text but not comments, documentation
/// comments, whitespace or line breaks. Line endings inside tokens are normalised.
/// </summary>
internal static class TokenComparer
{
    private sealed record Item(SyntaxKind Kind, string Text, int Line);

    public static TokenDifference? FirstDifference(string before, string after)
    {
        var left = Tokens(before);
        var right = Tokens(after);
        for (var i = 0; i < Math.Min(left.Count, right.Count); i++)
        {
            if (left[i].Kind != right[i].Kind || left[i].Text != right[i].Text)
            {
                return new TokenDifference(right[i].Line, Describe(left[i]), Describe(right[i]));
            }
        }

        if (left.Count == right.Count)
        {
            return null;
        }

        return left.Count > right.Count
            ? new TokenDifference(right.Count > 0 ? right[^1].Line : 1, Describe(left[right.Count]), null)
            : new TokenDifference(right[left.Count].Line, null, Describe(right[left.Count]));
    }

    private static string Describe(Item item) => $"{item.Kind} '{item.Text}'";

    private static List<Item> Tokens(string source)
    {
        var items = new List<Item>();
        foreach (var token in CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTokens())
        {
            AddToken(token, items);
        }

        return items;
    }

    private static void AddToken(SyntaxToken token, List<Item> items)
    {
        AddTrivia(token.LeadingTrivia, items);
        items.Add(new Item(token.Kind(), Normalise(token.Text), Line(token)));
        AddTrivia(token.TrailingTrivia, items);
    }

    private static void AddTrivia(SyntaxTriviaList trivia, List<Item> items)
    {
        foreach (var piece in trivia)
        {
            if (piece.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia || IsComment(piece))
            {
                continue;
            }

            if (piece.HasStructure)
            {
                foreach (var token in piece.GetStructure()!.DescendantTokens())
                {
                    AddToken(token, items);
                }
            }
            else
            {
                items.Add(new Item(piece.Kind(), Normalise(piece.ToString()), piece.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
            }
        }
    }

    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.Kind() is SyntaxKind.SingleLineCommentTrivia
            or SyntaxKind.MultiLineCommentTrivia
            or SyntaxKind.SingleLineDocumentationCommentTrivia
            or SyntaxKind.MultiLineDocumentationCommentTrivia;

    private static int Line(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static string Normalise(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
