using System.Text.RegularExpressions;

namespace GroupDocs.Total.Mcp.Tools.Redaction;

/// <summary>Shared by the tools that replace what a regular expression matches.</summary>
internal static class RedactionPattern
{
    /// <summary>Matches a comment as a whole, with all its lines.</summary>
    public const string WholeText = "(?s).+";

    /// <summary>
    /// Says what is wrong with a pattern, or returns null. ".*" and "\d*" also match an empty text. After such a match
    /// the engine searches the same place again, until the memory is used up.
    /// </summary>
    public static string? FindProblem(string pattern)
    {
        try
        {
            return new[] { "", "Ab 1" }.Any(text => Regex.Matches(text, pattern).Any(match => match.Length == 0))
                ? $"the pattern '{pattern}' also matches an empty text. Use '+' instead of '*', for example '.+' instead of '.*'."
                : null;
        }
        catch (ArgumentException)
        {
            return null; // Not a valid pattern. The engine says where the mistake is.
        }
    }
}
