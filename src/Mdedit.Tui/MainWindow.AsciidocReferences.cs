using System.Text.RegularExpressions;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Mdedit.Core;
using Shared.Tui;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private void AddReferenceCommands(List<PaletteCommand> commands)
    {
        if (!IsAsciidoc || _editing) return;
        var doc = _view.Document;
        int at = _view.CursorOffset;
        int line = at == 0 ? 0 : doc.Text.LastIndexOf('\n', at - 1) + 1;
        int last = doc.Text.IndexOf('\n', line);
        if (last < 0) last = doc.Text.Length;
        string directive = doc.Text[line..last].TrimEnd('\r');
        var include = Regex.Match(directive, @"^include::([^\[]+)\[");
        if (include.Success)
        {
            string path = include.Groups[1].Value;
            if (!path.Contains('{') && LinkTargets.Classify(path) is LinkTarget.File file)
                commands.Add(new("Open included file", () => FollowFile(file.Path, file.Fragment)));
            if (!_reading) commands.Add(new("Edit include directive", () => OpenSourceRange(line, line + directive.Length)));
        }

        if (!doc.ExpansionEnds.TryGetValue(at, out int end)) return;
        if (doc.Text[at] == '{')
        {
            string name = doc.Text[(at + 1)..(end - 1)];
            var definition = Regex.Matches(doc.Text[..at], "^:" + Regex.Escape(name) + ":.*",
                RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).LastOrDefault();
            if (definition != null)
                commands.Add(new("Go to attribute definition", () =>
                {
                    ShowEdit();
                    _editor.PlaceCaret(definition.Index, null);
                }));
        }
        if (_reading) return;
        commands.Add(new("Edit reference", () => OpenSourceRange(at, end)));
        commands.Add(new("Convert to text", () =>
        {
            string shown = string.Concat(doc.Blocks.Where(b => b.Start <= at && at < b.End)
                .SelectMany(b => b.Runs.SelectMany(run => run.Cells.Where(c => c.IsMapped && b.Start + c.Offset == at)))
                .Select(c => c.Text));
            if (shown.Length == 0) return;
            ApplyViewEdit(new ViewEditResult.Replacement(at, end - at, shown, at + shown.Length), RunKind.Structure, null, false);
            EndRun();
        }));
    }
}
