using System.Text;
using System.Text.RegularExpressions;

namespace TwelveFactor.Analyzers.Configuration;

/// <summary>
/// A path glob, matched against paths relative to the directory that holds twelvefactor.json.
/// <c>*</c> matches within one path segment, <c>**</c> matches any number of segments,
/// <c>?</c> matches one character and <c>{a,b}</c> matches either alternative.
/// Matching ignores case and treats <c>\</c> and <c>/</c> alike.
/// </summary>
public sealed class Glob
{
    private readonly Regex _regex;

    private Glob(string pattern, Regex regex)
    {
        Pattern = pattern;
        _regex = regex;
    }

    public string Pattern { get; }

    public static Glob Create(string pattern)
    {
        string p = NormalizePath(pattern);
        if (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p.Substring(2);
        }

        p = p.TrimStart('/');
        var sb = new StringBuilder("^");
        Translate(p, sb);
        sb.Append('$');
        var regex = new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return new Glob(pattern, regex);
    }

    public bool IsMatch(string relativePath)
    {
        string path = NormalizePath(relativePath).TrimStart('/');
        try
        {
            return _regex.IsMatch(path);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public override string ToString() => Pattern;

    public static string NormalizePath(string path) => path.Replace('\\', '/');

    /// <summary>
    /// Returns <paramref name="fullPath"/> relative to <paramref name="rootDirectory"/> with forward slashes,
    /// or null when the path is not under the root.
    /// </summary>
    public static string? GetRelativePath(string rootDirectory, string fullPath)
    {
        string root = NormalizePath(rootDirectory);
        if (!root.EndsWith("/", StringComparison.Ordinal))
        {
            root += "/";
        }

        string file = NormalizePath(fullPath);
        return file.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? file.Substring(root.Length) : null;
    }

    private static void Translate(string p, StringBuilder sb)
    {
        for (int i = 0; i < p.Length; i++)
        {
            char c = p[i];
            switch (c)
            {
                case '*':
                    bool isDouble = i + 1 < p.Length && p[i + 1] == '*';
                    if (!isDouble)
                    {
                        sb.Append("[^/]*");
                        break;
                    }

                    bool atSegmentStart = i == 0 || p[i - 1] == '/';
                    int after = i + 2;
                    if (atSegmentStart && after < p.Length && p[after] == '/')
                    {
                        // "**/" matches zero or more whole directories.
                        sb.Append("(?:.*/)?");
                        i = after;
                    }
                    else
                    {
                        sb.Append(".*");
                        i++;
                    }

                    break;
                case '?':
                    sb.Append("[^/]");
                    break;
                case '{':
                    int close = p.IndexOf('}', i + 1);
                    if (close < 0)
                    {
                        sb.Append(Regex.Escape("{"));
                        break;
                    }

                    string[] alternatives = p.Substring(i + 1, close - i - 1).Split(',');
                    sb.Append("(?:");
                    for (int a = 0; a < alternatives.Length; a++)
                    {
                        if (a > 0)
                        {
                            sb.Append('|');
                        }

                        Translate(alternatives[a], sb);
                    }

                    sb.Append(')');
                    i = close;
                    break;
                default:
                    sb.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }
    }
}
