namespace Shared.Core;

/// <summary>
/// One line of a gitignore file, or one glob of the find row, as the matcher for paths relative to the folder the line belongs to. The syntax
/// is that of gitignore(5): a blank line or a line that starts with <c>#</c> is no pattern, a leading <c>!</c> negates, a trailing <c>/</c>
/// matches folders only, and a glob with a slash at its start or middle is anchored to its folder while any other matches a name at any depth.
/// </summary>
/// <remarks>
/// <para>
/// Two shapes are matched by string operations: a plain name or path with no wildcard, and a star followed by a plain suffix such as
/// <c>*.log</c>. They are chosen when the pattern is parsed. Each gives the same answer as the general matcher, which the tests check.
/// </para>
/// <para>
/// Paths are compared with the letter case of <see cref="PathComparison"/>. A path uses <c>/</c> between its names and has no leading or trailing
/// <c>/</c>; a caller on Windows converts the separator first.
/// </para>
/// </remarks>
public sealed class GlobPattern
{
    private readonly GlobSegment[] _segments;
    private readonly Shape _shape;
    private readonly string _text;
    private readonly bool _ignoreCase;

    private GlobPattern(GlobSegment[] segments, Shape shape, string text, bool ignoreCase, bool negated, bool folderOnly, bool anchored)
    {
        _segments = segments;
        _shape = shape;
        _text = text;
        _ignoreCase = ignoreCase;
        Negated = negated;
        FolderOnly = folderOnly;
        Anchored = anchored;
    }

    /// <summary>The shape that <see cref="Matches"/> uses. The general shape is the matcher over the segments.</summary>
    private enum Shape
    {
        /// <summary>A plain name or path: compared with the name, or the whole path when anchored.</summary>
        Literal,

        /// <summary>A star followed by a plain suffix, compared with the end of the path.</summary>
        Suffix,

        /// <summary>Any other pattern: matched segment by segment.</summary>
        General,
    }

    /// <summary>Whether the line is a negated pattern: its match re-includes what an earlier pattern ignored.</summary>
    public bool Negated { get; }

    /// <summary>Whether the pattern matches folders only, as a line with a trailing slash does.</summary>
    public bool FolderOnly { get; }

    /// <summary>
    /// Whether the pattern is matched against the whole relative path from the folder of its file. A pattern with a slash at its start or middle
    /// is anchored; any other matches the last name of the path, at any depth.
    /// </summary>
    public bool Anchored { get; }

    /// <summary>
    /// Parses one line of a gitignore file. A leading <c>!</c> negates, and a trailing <c>/</c> limits the pattern to folders. Letter case follows
    /// <see cref="PathComparison"/>.
    /// </summary>
    /// <param name="line">The line, without its line feed. A trailing carriage return is removed.</param>
    /// <param name="pattern">The pattern when the line is one, otherwise null.</param>
    /// <returns>Whether the line holds a pattern. A blank line and a comment hold none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is <c>null</c>.</exception>
    public static bool TryParse(string line, out GlobPattern? pattern)
    {
        return Parse(line, GlobCase.Default, fastPaths: true, allowNegation: true, out pattern);
    }

    /// <summary>
    /// Whether a relative path matches this pattern. A folder-only pattern never matches a file. The result does not account for negation:
    /// a negated pattern that matches answers true, and its owner decides what that means.
    /// </summary>
    /// <param name="relativePath">The path relative to the folder of the pattern's file, with <c>/</c> between names.</param>
    /// <param name="isFolder">Whether the path is a folder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="relativePath"/> is <c>null</c>.</exception>
    public bool Matches(string relativePath, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        if (FolderOnly && !isFolder)
        {
            return false;
        }

        StringComparison comparison = _ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return _shape switch
        {
            Shape.Literal => string.Equals(Anchored ? relativePath : LastName(relativePath), _text, comparison),

            // The suffix holds no slash, so a path that ends with it has a last name that ends with it too.
            Shape.Suffix => relativePath.EndsWith(_text, comparison),

            _ => MatchesGeneral(relativePath, isFolder),
        };
    }

    /// <summary>Whether the pattern is matched by a string operation rather than the general matcher. The tests check which shape is chosen.</summary>
    internal bool IsFastPath => _shape != Shape.General;

    /// <summary>
    /// Matches with the general matcher, whatever the shape of the pattern. The tests compare it with <see cref="Matches"/>.
    /// </summary>
    internal bool MatchesGeneral(string relativePath, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        if (FolderOnly && !isFolder)
        {
            return false;
        }

        return Anchored
            ? GlobMatcher.MatchPath(_segments, relativePath, _ignoreCase)
            : GlobMatcher.MatchName(_segments[0].Tokens, LastName(relativePath), _ignoreCase);
    }

    /// <summary>
    /// Parses a line. <paramref name="fastPaths"/> lets a pattern take one of the string shapes; <paramref name="allowNegation"/> is false for the
    /// globs of the find row, where a leading <c>!</c> is an ordinary character.
    /// </summary>
    internal static bool Parse(string line, bool ignoreCase, bool fastPaths, bool allowNegation, out GlobPattern? pattern)
    {
        ArgumentNullException.ThrowIfNull(line);

        pattern = null;
        string text = line.EndsWith('\r') ? line[..^1] : line;
        if (text.StartsWith('#'))
        {
            return false;
        }

        text = TrimTrailingSpaces(text);

        bool negated = false;
        if (allowNegation && text.StartsWith('!'))
        {
            negated = true;
            text = text[1..];
        }

        bool folderOnly = false;
        if (text.EndsWith('/'))
        {
            folderOnly = true;
            text = text[..^1];
        }

        bool anchored = false;
        if (text.StartsWith('/'))
        {
            anchored = true;
            text = text[1..];
        }

        if (text.Length == 0)
        {
            return false;
        }

        anchored |= text.Contains('/');
        GlobSegment[] segments = GlobMatcher.Compile(text);
        string shapeText = string.Empty;
        Shape shape = fastPaths ? ShapeOf(segments, anchored, out shapeText) : Shape.General;
        pattern = new GlobPattern(segments, shape, shapeText, ignoreCase, negated, folderOnly, anchored);
        return true;
    }

    /// <summary>
    /// The shape of a compiled glob, and the text that the shape compares with. A literal is the characters of its segments joined with a slash.
    /// </summary>
    private static Shape ShapeOf(GlobSegment[] segments, bool anchored, out string text)
    {
        text = string.Empty;
        if (segments.All(segment => !segment.DoubleStar && segment.Tokens.All(token => token.Kind == GlobTokenKind.Char)))
        {
            text = string.Join('/', segments.Select(segment => LiteralOf(segment.Tokens, 0)));
            return Shape.Literal;
        }

        if (!anchored && segments.Length == 1 && segments[0].Tokens.Length > 0 && segments[0].Tokens[0].Kind == GlobTokenKind.AnyRun
            && segments[0].Tokens.Skip(1).All(token => token.Kind == GlobTokenKind.Char))
        {
            text = LiteralOf(segments[0].Tokens, 1);
            return Shape.Suffix;
        }

        return Shape.General;
    }

    /// <summary>The characters of the tokens from <paramref name="start"/> on, which all are plain characters.</summary>
    private static string LiteralOf(GlobToken[] tokens, int start)
    {
        var chars = new char[tokens.Length - start];
        for (int i = start; i < tokens.Length; i++)
        {
            chars[i - start] = tokens[i].Char;
        }

        return new string(chars);
    }

    /// <summary>
    /// Removes the spaces at the end of a line, except those that a backslash escapes. A backslash that escapes a character keeps it, so
    /// the escape is still there for the tokens to read.
    /// </summary>
    private static string TrimTrailingSpaces(string text)
    {
        int keep = 0;
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i += 2;
                keep = i;
            }
            else if (text[i] == ' ')
            {
                i++;
            }
            else
            {
                i++;
                keep = i;
            }
        }

        return text[..keep];
    }

    /// <summary>The last name of a relative path, which is the path itself when it has no slash.</summary>
    private static string LastName(string relativePath)
    {
        int slash = relativePath.LastIndexOf('/');
        return slash < 0 ? relativePath : relativePath[(slash + 1)..];
    }
}
