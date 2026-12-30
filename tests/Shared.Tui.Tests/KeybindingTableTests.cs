using System.Text.RegularExpressions;

namespace Shared.Tui.Tests;

/// <summary>
/// Keeps <c>docs/keybindings.md</c> and the code together. For each project under <c>src</c>, the keys with a modifier and the function
/// keys that its source names must be the keys that have a text in its column of the tables, both ways. Bare keys are not checked, and
/// a capital letter (Shift and a letter) counts as a bare key.
/// </summary>
public sealed class KeybindingTableTests
{
    private const string TableFile = "docs/keybindings.md";

    // The columns of the tables after Key, in order, and the project that each stands for.
    private static readonly (string Column, string Project)[] Columns =
    [
        ("cmdr", "Cmdr.Tui"), ("termex", "Termex"), ("mdedit", "Mdedit.Tui"), ("scratchpad", "Scratchpad.Tui"),
        ("csvedit", "Csvedit.Tui"), ("cfgedit", "Cfgedit.Tui"), ("logvu", "Logvu.Tui"), ("dbx", "Dbx"), ("smgr", "Smgr"),
        ("services", "Services.Tui"), ("processes", "Processes.Tui"), ("cleanup", "Cleanup.Tui"), ("shared", "Shared.Tui"),
    ];

    // Keys that a project handles in a way that the scan cannot see.
    private static readonly (string Project, string Keys, string Reason)[] Unseen =
    [
        ("Shared.Tui", "Shift+Up Shift+Down Shift+Left Shift+Right Shift+PgUp Shift+PgDn Shift+Home Shift+End",
            "the data grid and the file list take Shift off the key (NoShift) and extend the selection or the marks"),
        ("Shared.Tui", "Ctrl+Shift+Home Ctrl+Shift+End", "the same, for the first and the last row"),
        ("Mdedit.Tui", "Shift+PgUp Shift+PgDn Shift+Home Shift+End", "the view takes Shift off the key and extends the selection"),
        ("Scratchpad.Tui", "Shift+Up Shift+Down Shift+Left Shift+Right Alt+Up Alt+Down Alt+Left Alt+Right",
            "a loop over the four arrows adds Shift or Alt"),
        ("Scratchpad.Tui", "Ctrl+Up Ctrl+Down Ctrl+Left Ctrl+Right Ctrl+Shift+Up Ctrl+Shift+Down Ctrl+Shift+Left Ctrl+Shift+Right",
            "the same loop adds Ctrl and Ctrl+Shift"),
        ("Scratchpad.Tui", "Shift+PgUp Shift+PgDn Shift+Home Shift+End Ctrl+Shift+Home Ctrl+Shift+End Shift+Tab",
            "the travel keys are compared with Shift taken off"),
        ("Termex", "Shift+Up Shift+Down Shift+PgUp Shift+PgDn Shift+Home Shift+End",
            "a preview without a cursor takes Shift and Ctrl off the key and scrolls"),
        ("Termex", "Ctrl+Up Ctrl+Down Ctrl+Left Ctrl+Right Ctrl+PgUp Ctrl+PgDn Ctrl+Home Ctrl+End", "the same"),
        ("Dbx", "Ctrl+5", "DbxHints.Canonical matches on the key code: a legacy terminal sends Ctrl+] as Ctrl+5"),
    ];

    private static readonly Dictionary<string, string> KeyNames = new(StringComparer.Ordinal)
    {
        ["CursorUp"] = "Up", ["CursorDown"] = "Down", ["CursorLeft"] = "Left", ["CursorRight"] = "Right",
        ["PageUp"] = "PgUp", ["PageDown"] = "PgDn", ["Delete"] = "Del", ["InsertChar"] = "Insert",
    };

    // The keys of InsertKeys, which the applications use by these names (Entry is the same key as Column).
    private static readonly Dictionary<string, string> InsertKeyNames = new(StringComparer.Ordinal)
    {
        ["Row"] = "Alt+;", ["RowAbove"] = "Alt+Shift+;", ["Column"] = "Ctrl+;", ["ColumnLeft"] = "Ctrl+Shift+;",
        ["Entry"] = "Ctrl+;",
    };

    // Strings and character literals are matched so that a // inside one is not taken as a comment.
    private static readonly Regex CommentOrLiteral = new(
        "(?<comment>//[^\n]*|/\\*.*?\\*/)|\"\"\".*?\"\"\"|@\"(?:[^\"]|\"\")*\"|\"(?:\\\\.|[^\"\\\\\n])*\"|'(?:\\\\.|[^'\\\\\n])+'",
        RegexOptions.Singleline);

    private static readonly Regex KeyExpression = new(
        @"(?:\bKey\.(?<name>[A-Za-z0-9]+)|\bnew\s+Key\s*\(\s*'(?<char>\\?.)'\s*\))(?<modifiers>(?:\s*\.With(?:Ctrl|Alt|Shift)\b)*)");

    private static readonly Regex InsertKeyExpression = new(@"\bInsertKeys\.(?<name>Row|RowAbove|Column|ColumnLeft|Entry)\b");

    [Fact]
    public void The_table_has_the_keys_of_the_code()
    {
        string root = RepositoryRoot();
        var problems = new List<string>();
        Dictionary<string, HashSet<string>> table = ReadTable(Path.Combine(root, TableFile), problems);
        var code = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string folder in Directory.GetDirectories(Path.Combine(root, "src")))
        {
            string project = Path.GetFileName(folder);
            HashSet<string> keys = Scan(folder);
            foreach ((_, string unseen, _) in Unseen.Where(entry => entry.Project == project))
            {
                keys.UnionWith(unseen.Split(' '));
            }

            if (keys.Count > 0 && Columns.All(column => column.Project != project))
            {
                problems.Add($"{project}: has keys ({string.Join(' ', keys.Order(StringComparer.Ordinal))}) and no column");
            }

            code[project] = keys;
        }

        foreach ((string column, string project) in Columns)
        {
            HashSet<string> inCode = code.GetValueOrDefault(project) ?? [];
            HashSet<string> inTable = table[column];
            problems.AddRange(inCode.Except(inTable).Order(StringComparer.Ordinal).Select(key => $"{column}: {key} is missing in the table"));
            problems.AddRange(inTable.Except(inCode).Order(StringComparer.Ordinal).Select(key => $"{column}: {key} is no longer in the code"));
        }

        Assert.True(problems.Count == 0, $"{TableFile} and the code differ:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }

    // The keys that have a text, per column, from every table whose header is Key and the columns.
    private static Dictionary<string, HashSet<string>> ReadTable(string path, List<string> problems)
    {
        var keys = Columns.ToDictionary(column => column.Column, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        string[] header = ["Key", .. Columns.Select(column => column.Column)];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool inTable = false;
        foreach (string line in File.ReadAllLines(path))
        {
            if (!line.StartsWith('|'))
            {
                inTable = false;
                continue;
            }

            string[] cells = line.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
            if (cells.SequenceEqual(header))
            {
                inTable = true;
                continue;
            }

            if (!inTable || cells[0].StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            if (cells.Length != header.Length)
            {
                problems.Add($"{cells[0]}: the row has {cells.Length} cells, not {header.Length}");
                continue;
            }

            if (!seen.Add(cells[0]))
            {
                problems.Add($"{cells[0]}: has two rows");
            }

            for (int i = 1; i < cells.Length; i++)
            {
                if (cells[i].Length > 0)
                {
                    keys[header[i]].Add(cells[0]);
                }
            }
        }

        return keys;
    }

    // The keys that the sources of one project name, comments left out.
    private static HashSet<string> Scan(string folder)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            string[] parts = Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar);
            if (parts.Contains("bin") || parts.Contains("obj"))
            {
                continue;
            }

            string source = CommentOrLiteral.Replace(File.ReadAllText(file), match => match.Groups["comment"].Success ? " " : match.Value);
            foreach (Match match in KeyExpression.Matches(source))
            {
                if (Name(match) is { } key)
                {
                    keys.Add(key);
                }
            }

            keys.UnionWith(InsertKeyExpression.Matches(source).Select(match => InsertKeyNames[match.Groups["name"].Value]));
        }

        return keys;
    }

    // The table's notation of a key expression (Ctrl+Alt+Shift+Name), or null for a bare key.
    private static string? Name(Match match)
    {
        string modifiers = match.Groups["modifiers"].Value;
        bool ctrl = modifiers.Contains("WithCtrl", StringComparison.Ordinal);
        bool alt = modifiers.Contains("WithAlt", StringComparison.Ordinal);
        bool shift = modifiers.Contains("WithShift", StringComparison.Ordinal);
        string name = match.Groups["char"].Success ? match.Groups["char"].Value.TrimStart('\\') : match.Groups["name"].Value;
        bool function = Regex.IsMatch(name, "^F([1-9]|1[0-2])$") && !match.Groups["char"].Success;
        bool letter = name.Length == 1 && char.IsAsciiLetter(name[0]);
        if (!function && !ctrl && !alt && (!shift || letter))
        {
            return null;
        }

        if (name.Length == 2 && name[0] == 'D' && char.IsAsciiDigit(name[1]))
        {
            name = name[1..];
        }
        else if (match.Groups["char"].Success && letter)
        {
            name = name.ToUpperInvariant();
        }

        return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + KeyNames.GetValueOrDefault(name, name);
    }

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Cmdr.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new DirectoryNotFoundException("No Cmdr.slnx above the test's output folder.");
    }
}
