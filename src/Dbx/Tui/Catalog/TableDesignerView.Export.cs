using System.Text;
using Shared.Core;
using Shared.Tui;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView
{
    private void ExportCsv()
    {
        if (!CommitCell())
            return;

        string basename = new string(Draft.Name.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
        if (string.IsNullOrWhiteSpace(basename))
            basename = "table";
        NamePromptDialog.Ask(_context.App, "Export CSV", "Path", basename + ".csv", path =>
        {
            if (string.IsNullOrWhiteSpace(path))
                return "Enter a path.";
            try
            {
                if (File.Exists(path) && Confirm.Choose(_context.App, "Export CSV", Confirm.FileQuestion(path, "Overwrite this file?"), "_Cancel", "_Overwrite") != 1)
                    return "Export cancelled.";
                var lines = new List<string> { DelimitedText.Format(["Schema", "Table", "Name", "Type", "Nulls", "Key", "Default"], ',') };
                foreach (var column in Draft.Columns)
                    lines.Add(DelimitedText.Format([Draft.Schema, Draft.Name, column.Name, column.Type, column.Nullable ? "null" : "not null", column.Key > 0 ? $"PK {column.Key}" : "", column.Default], ','));
                AtomicFile.WriteExact(path, Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
                Notice("CSV exported.");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        });
    }
}
