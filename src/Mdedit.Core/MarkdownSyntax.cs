using System.Collections.Immutable;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core;

/// <summary>Markdown, parsed by <see cref="MdPipeline"/>. Its anchors are GitHub's (see <see cref="HeadingAnchors"/>).</summary>
public sealed class MarkdownSyntax : IDocumentSyntax
{
    private MarkdownSyntax()
    {
    }

    /// <summary>The shared instance.</summary>
    public static MarkdownSyntax Instance { get; } = new();

    /// <inheritdoc/>
    public string Name => "Markdown";

    /// <inheritdoc/>
    public bool CanEditView => true;

    /// <inheritdoc/>
    public RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null) => RenderDocument.Parse(text, colorizer);

    /// <inheritdoc/>
    public string CopySource(RenderDocument doc, int start, int end) => TextExtraction.Markdown(doc, start, end);

    /// <inheritdoc/>
    public ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc) => HeadingAnchors.Of(doc);

    /// <inheritdoc/>
    public ImmutableArray<InlineMark> FormatMarks(InlineFormatKind kind) => kind switch
    {
        InlineFormatKind.Bold => [new("**", "**", false), new("__", "__", true)],
        InlineFormatKind.Italic => [new("*", "*", false), new("_", "_", true)],
        _ => [],
    };

    /// <summary>
    /// Fences of the two shortest lengths that are no run of backticks in the text, then one longer than every run of backticks in the
    /// text and in the paragraph around it, which no run there can close or open. There is a blank inside each end where CommonMark
    /// needs one to keep the text. A pipe is escaped in a table cell.
    /// </summary>
    /// <inheritdoc/>
    public IReadOnlyList<InlineCodeForm> InlineCodeForms(string code, bool inTableCell, string around)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(around);

        HashSet<int> runs = BacktickRuns(code);

        // One blank is stripped from each end when both ends have one and the text is not all blanks; a backtick at an end needs the blank.
        bool pad = code.StartsWith('`') || code.EndsWith('`') || (code.StartsWith(' ') && code.EndsWith(' ') && code.Trim(' ').Length > 0);
        string blank = pad ? " " : string.Empty;
        string text = inTableCell ? code.Replace("|", @"\|", StringComparison.Ordinal) : code;
        List<int> lengths = Enumerable.Range(1, runs.Count + 2).Where(length => !runs.Contains(length)).Take(2).ToList();
        int longer = BacktickRuns(around).Concat(runs).DefaultIfEmpty(0).Max() + 1;
        if (!lengths.Contains(longer))
        {
            lengths.Add(longer);
        }

        return lengths
            .Select(length => new string('`', length))
            .Select(fence => new InlineCodeForm(fence + blank, text, blank + fence))
            .ToArray();
    }

    /// <summary>The lengths of the runs of backticks of a text.</summary>
    private static HashSet<int> BacktickRuns(string text)
    {
        var runs = new HashSet<int>();
        for (int index = 0, run = 0; index < text.Length; index++)
        {
            run = text[index] == '`' ? run + 1 : 0;
            if (run > 0 && (index + 1 == text.Length || text[index + 1] != '`'))
            {
                runs.Add(run);
            }
        }

        return runs;
    }
}
