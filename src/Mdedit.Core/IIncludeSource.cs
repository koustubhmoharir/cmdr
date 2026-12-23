namespace Mdedit.Core;

/// <summary>Reads the files that a document includes. The parser has no file access of its own.</summary>
public interface IIncludeSource
{
    /// <summary>The text of an included file, or null when it cannot be shown (missing, too large, not text, not a local file).</summary>
    /// <param name="target">The target as written in the source, relative to the folder of the document unless it is absolute.</param>
    string? Read(string target);
}
