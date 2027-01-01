using System.IO.Compression;
using System.Text;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Termex;
using JobFunc = System.Func<Shared.Core.FileJobRequest, Shared.Core.IFileJobHost, Shared.Core.FileJobProgress, System.Threading.CancellationToken, Shared.Core.FileJobResult>;

namespace Termex.Tests;

/// <summary>
/// The archive tab, driven through the workspace and its keys: the reading and its failure, the navigation, the marks, find, the preview, the read-only
/// text tab, the copy out with and without a split, the jobs of the tab, the extract, the left-out entries and the formats. Pure pieces (the factory's
/// matches, the entry paths, the reading of an entry and of a preview, the permission text) are tested without a workspace.
/// </summary>
public sealed class ArchiveTabTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("termex-archive-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A zip with one text entry in a folder, written to the test folder.
    private string MakeZip(string name, string entry, string text)
    {
        string path = Path.Combine(_folder, name);
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            ZipArchiveEntry item = zip.CreateEntry(entry);
            using var writer = new StreamWriter(item.Open());
            writer.Write(text);
        }

        return path;
    }

    [Theory]
    [InlineData("backup.zip", true)]
    [InlineData("backup.TAR.GZ", true)]
    [InlineData("notes.txt", false)]
    [InlineData("doc.docx", false)]
    public void The_archive_factory_matches_the_archive_suffixes_only(string name, bool matches)
    {
        var factory = new ArchiveEditorFactory(new TextDisplayOptions());

        Assert.Equal(matches, factory.Matches(name));
    }

    [Fact]
    public void An_entry_path_maps_to_a_full_path_under_the_archive_and_back()
    {
        string archive = Path.Combine(_folder, "backup.zip");

        string full = ArchiveEntries.FullPathOf(archive, "dir/file.cs");

        Assert.Equal("dir/file.cs", ArchiveEntries.EntryPathOf(archive, full).Replace('\\', '/'));
    }

    [Fact]
    public void An_entry_is_read_as_text_from_the_archive()
    {
        string archive = MakeZip("backup.zip", "dir/file.cs", "class A {}\n");
        using ArchiveDocument document = ArchiveDocument.Open(archive, CancellationToken.None);

        SourceText text = ReadOnlyTextSession.ReadEntry(document.Listing, "dir/file.cs", 11, CancellationToken.None);

        Assert.Equal("class A {}\n", text.Text);
    }

    [Fact]
    public void An_entry_declared_above_the_text_limit_is_refused_without_reading_it()
    {
        string archive = MakeZip("backup.zip", "big.txt", "x");
        using ArchiveDocument document = ArchiveDocument.Open(archive, CancellationToken.None);

        Exception error = Assert.ThrowsAny<Exception>(() => ReadOnlyTextSession.ReadEntry(document.Listing, "big.txt", TextEditorFactory.MaxBytes + 1, CancellationToken.None));

        Assert.Contains("16 MiB", error.Message);
    }

    [Fact]
    public void A_preview_of_a_large_text_is_cut_inside_one_megabyte_and_says_so()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("line of text\n", 200_000)));
        using var stream = new MemoryStream(bytes);

        PreviewRead read = PreviewText.ReadStream(stream, "big.txt", bytes.Length, DateTime.UtcNow, CancellationToken.None);

        Assert.Null(read.Refusal);
        Assert.True(read.File!.Cut);
        Assert.True(Encoding.UTF8.GetByteCount(read.File.Text) <= PreviewText.LimitBytes);
    }

    [Fact]
    public void A_binary_entry_is_refused_by_the_preview()
    {
        byte[] bytes = [0x7F, 0x45, 0x4C, 0x46, 0, 1, 2, 0, 3];
        using var stream = new MemoryStream(bytes);

        PreviewRead read = PreviewText.ReadStream(stream, "tool.bin", bytes.Length, DateTime.UtcNow, CancellationToken.None);

        Assert.Null(read.File);
        Assert.NotNull(read.Refusal);
    }

    [Theory]
    [InlineData(0x9EDu, false, "-rwsr-xr-x")]   // 04755: set-user-id, executable
    [InlineData(0x5A0u, false, "-rw-r-S---")]   // 02640: set-group-id, not executable
    [InlineData(0x3FFu, true, "drwxrwxrwt")]    // 01777: sticky folder
    [InlineData(0xA1FFu, false, "lrwxrwxrwx")]  // 120777: link
    public void The_permissions_of_an_entry_are_the_same_text_the_file_reader_gives(uint mode, bool folder, string expected)
    {
        string archive = Path.Combine(_folder, "modes.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            ZipArchiveEntry item = zip.CreateEntry(folder ? "item/" : "item");
            item.ExternalAttributes = (int)(mode << 16);
            if (!folder)
            {
                using var writer = new StreamWriter(item.Open());
                writer.Write("x");
            }
        }

        using ArchiveDocument document = ArchiveDocument.Open(archive, CancellationToken.None);
        FolderEntry entry = ArchiveEntries.Of(archive, document.Listing.Find("item")!);

        // The reader gives the same text for the same mode, with the type bits of the entry's kind.
        uint typed = (mode & 0xFFFu) | (folder ? 0x4000u : expected[0] == 'l' ? 0xA000u : 0x8000u);
        Assert.Equal(expected, entry.Details!.Permissions);
        Assert.Equal(expected, FileDetailsReader.PermissionText(typed, expected[0] == 'l'));
    }

    // ---- The tab in the workspace ----

    internal sealed class Context
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required string Root { get; init; }
        public required string Parent { get; init; }
        public List<string> Errors { get; } = [];
        public List<(string Title, IReadOnlyList<FileJobError> Errors)> Problems { get; } = [];
        public string ArchiveName { get; set; } = "src.zip";
        public string Archive => Path.Combine(Root, ArchiveName);
        public string Destination => Path.Combine(Parent, "dest");
        public ArchiveSession? Session => Workspace.Active as ArchiveSession;
        public ArchiveView View => Session!.ArchiveView;
        public BrowserView Browser => Descendants(Workspace).OfType<BrowserView>().Single();

        private static IEnumerable<View> Descendants(View view) =>
            view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));
    }

    // A zip with a folder, a file in it, a file at the top, and an entry that the extraction refuses.
    internal static void MakeSource(string root)
    {
        using var zip = ZipFile.Open(Path.Combine(root, "src.zip"), ZipArchiveMode.Create);
        Write(zip, "docs/a.txt", "alpha\nbeta\n");
        Write(zip, "docs/deep/b.py", "import os\nprint(1)\n");
        Write(zip, "top.txt", "top\n");
        Write(zip, "../evil", "e");
    }

    internal static void Write(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }

    // Runs the steps on the UI loop of a workspace over a new folder, which setup fills. The archive and the text factories are the real ones. The
    // prompts answer by default unless the test asks for the real conflict question.
    internal static void Run(
        Action<string> setup,
        Func<Context, IEnumerable<bool>> steps,
        JobFunc? job = null,
        bool realConflicts = false,
        int width = 100,
        int height = 30,
        Action<ArchiveEditorFactory>? configure = null)
    {
        string parent = Path.Combine(Path.GetTempPath(), $"termex-archive-{Guid.NewGuid():N}");
        string root = Path.Combine(parent, "docs");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(parent, "dest"));
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var text = new TextEditorFactory();
            var archives = new ArchiveEditorFactory(text.Display);
            configure?.Invoke(archives);
            using var workspace = new Workspace(app, [archives, text], root, null, job);
            var context = new Context { App = app, Workspace = workspace, Root = root, Parent = parent };
            workspace.ReportError = context.Errors.Add;
            workspace.WriteRaw = _ => { };
            workspace.EditorPrompt = (_, _, _, _) => throw new InvalidOperationException("A question about the editor was asked.");
            if (!realConflicts) workspace.ConflictPrompt = (_, answered) => answered(null);
            workspace.SetAsidePrompt = (_, answered) => answered(null);
            workspace.ProblemsPrompt = (title, errors, closed) => { context.Problems.Add((title, errors)); closed(); };
            workspace.StopPrompt = (_, _, _) => 1;
            UiScenario.Run(app, workspace, () => steps(context));
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    internal static void Press(Context c, Key key) => c.App.Keyboard.RaiseKeyDownEvent(key);

    internal static List<string> Lines(Context c) =>
        Enumerable.Range(0, c.App.Screen.Height).Select(row => UiScenario.Row(c.App, row)).ToList();

    internal static string LastRow(Context c) => UiScenario.Row(c.App, c.App.Screen.Height - 1);

    // Opens the archive and waits until its list is shown, with the focus in the list.
    internal static IEnumerable<bool> OpenArchive(Context c)
    {
        Assert.True(c.Workspace.Open(c.Archive));
        foreach (bool tick in UiScenario.Until(() => c.Session?.ArchiveView.List is not null, "The archive")) yield return tick;
        c.View.List!.SetFocus();
    }

    // Waits until a row of the screen has the text. A timeout names the text and shows the screen, so that the run says what was drawn.
    internal static IEnumerable<bool> UntilShown(Context c, string text)
    {
        for (int waited = 0; !Lines(c).Any(line => line.Contains(text, StringComparison.Ordinal)); waited++)
        {
            if (waited > 400) throw new TimeoutException($"\"{text}\" is not shown:\n" + string.Join("\n", Lines(c)));
            yield return true;
        }
    }

    // Moves the cursor of a list down until its row is the name.
    internal static IEnumerable<bool> MoveTo(FileListView list, string name)
    {
        for (int i = 0; i < 10 && list.Current?.Name != name; i++)
        {
            list.NewKeyDownEvent(Key.CursorDown);
            yield return true;
        }

        Assert.Equal(name, list.Current?.Name);
    }

    // Enters a folder of the root of the archive, by its name in the list, and waits until its rows are read.
    internal static IEnumerable<bool> EnterFolder(Context c, string name)
    {
        foreach (bool tick in MoveTo(c.View.List!, name)) yield return tick;
        Press(c, Key.Enter);
        string folder = ArchiveEntries.FullPathOf(c.Archive, name);
        foreach (bool tick in UiScenario.Until(() => c.View.List!.Folder == folder && !c.View.List.IsLoading, "The folder")) yield return tick;
    }

    [Fact]
    public void An_archive_opens_at_once_and_its_entries_are_listed_when_it_is_read()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(c.Archive));
            Assert.IsType<ArchiveSession>(c.Workspace.Active);
            Assert.Contains(Lines(c), line => line.Contains("Reading src.zip"));

            foreach (bool tick in OpenArchive(c)) yield return tick;
            Assert.Equal(["docs", "top.txt"], c.View.List!.Entries.Select(e => e?.Name));
            Assert.Contains(Lines(c), line => line.Contains("2 items, zip, 1 left out"));
        }
    }

    [Fact]
    public void Enter_on_a_folder_shows_its_path_in_the_breadcrumbs_and_Alt_Left_returns_to_the_archive()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("src.zip › docs"));
            Assert.Equal(ArchiveEntries.FullPathOf(c.Archive, "docs"), c.View.List!.Folder);

            Press(c, Key.CursorLeft.WithAlt);
            foreach (bool tick in UiScenario.Until(() => c.View.List!.Folder == c.Archive, "The root")) yield return tick;
            Press(c, Key.CursorLeft.WithAlt);
            Assert.Equal(c.Archive, c.View.List!.Folder);
        }
    }

    [Fact]
    public void A_failed_first_read_takes_the_list_place_and_F5_reads_the_archive_again_after_it_is_fixed()
    {
        Run(root => File.WriteAllText(Path.Combine(root, "src.zip"), "not an archive"), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(c.Archive));
            foreach (bool tick in UiScenario.Until(() => Lines(c).Any(line => line.Contains("Press F5")), "The failure")) yield return tick;
            Assert.Null(c.View.List);
            Assert.Null(c.View.Document);

            var replacement = Path.Combine(Path.GetTempPath(), $"fixed-{Guid.NewGuid():N}.zip");
            try
            {
                using (var zip = ZipFile.Open(replacement, ZipArchiveMode.Create)) Write(zip, "a.txt", "a");
                File.Copy(replacement, c.Archive, overwrite: true);
            }
            finally
            {
                File.Delete(replacement);
            }

            Press(c, Key.F5);
            foreach (bool tick in UiScenario.Until(() => c.View.List is not null, "The list after F5")) yield return tick;
            Assert.Equal(["a.txt"], c.View.List!.Entries.Select(e => e?.Name));
        }
    }

    [Fact]
    public void A_failed_read_after_a_good_one_keeps_the_list_and_the_document_and_shows_the_failure_over_the_tab()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            ArchiveDocument? before = c.View.Document;
            FileListView list = c.View.List!;
            File.WriteAllText(c.Archive, "not an archive");

            Press(c, Key.F5);
            foreach (bool tick in UntilShown(c, "Press F5")) yield return tick;

            Assert.Same(list, c.View.List);
            Assert.Same(before, c.View.Document);
            Assert.Contains(Lines(c), line => line.Contains("2 items, zip, 1 left out"));
        }
    }

    [Fact]
    public void Closing_the_tab_while_the_archive_is_read_leaves_no_error()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(c.Archive));
            c.Workspace.Close(c.Session!);
            for (int i = 0; i < 20; i++) yield return true;

            Assert.Empty(c.Errors);
            Assert.Null(c.Workspace.Active as ArchiveSession);
        }
    }

    [Fact]
    public void Space_marks_the_cursor_and_the_status_counts_the_marks()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Press(c, Key.Space);
            foreach (bool tick in UiScenario.Until(() => Lines(c).Any(line => line.Contains("1 marked")), "The mark")) yield return tick;
            Assert.Equal(1, c.View.List!.MarkedCount);
        }
    }

    [Fact]
    public void Alt_S_opens_the_sort_menu_and_Escape_closes_it()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;

            // The menu is read and closed by a timer, as the status menu's tests do: a menu that is open while the steps wait is not left open.
            var rows = new List<string>();
            c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
                rows.AddRange(Lines(c));
                c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
                return false;
            });
            Press(c, Key.S.WithAlt);
            for (int i = 0; i < 100 && rows.Count == 0; i++) yield return true;
            Assert.NotEmpty(rows);
            foreach (bool tick in UiScenario.Until(() => c.App.TopRunnableView is not CommandPaletteDialog, "The menu closed")) yield return tick;
        }
    }

    [Fact]
    public void Ctrl_F_finds_the_entries_below_the_folder_and_Escape_clears_the_find()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Press(c, Key.F.WithCtrl);
            foreach (char ch in "b.py") c.App.Keyboard.RaiseKeyDownEvent((Key)ch);
            foreach (bool tick in UiScenario.Until(() => c.View.List!.MatchCount == 1, "The find")) yield return tick;
            Assert.Equal(["b.py"], c.View.List!.Entries.Select(e => e?.Name));
            Assert.True(c.View.FindOpen);

            Press(c, Key.Esc);
            Press(c, Key.Esc);
            foreach (bool tick in UiScenario.Until(() => !c.View.FindOpen, "The find closed")) yield return tick;
            Assert.Equal(2, c.View.List!.Entries.Count);
        }
    }

    [Fact]
    public void F5_in_the_list_keeps_an_open_find_and_its_text_and_the_focus()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Press(c, Key.F.WithCtrl);
            foreach (char ch in "b.py") c.App.Keyboard.RaiseKeyDownEvent((Key)ch);
            foreach (bool tick in UiScenario.Until(() => c.View.List!.MatchCount == 1, "The find")) yield return tick;
            c.View.List!.SetFocus();

            Press(c, Key.F5);
            foreach (bool tick in UiScenario.Until(() => c.View.List!.MatchCount == 1, "The find again")) yield return tick;
            Assert.True(c.View.FindOpen);
            Assert.Equal("b.py", c.View.FindRow.Field.Text);
            Assert.True(c.View.List!.HasFocus);
        }
    }

    [Fact]
    public void F5_after_a_change_on_disk_shows_the_new_entries()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            File.Delete(c.Archive);
            using (var zip = ZipFile.Open(c.Archive, ZipArchiveMode.Create)) Write(zip, "fresh.txt", "new");

            Press(c, Key.F5);
            foreach (bool tick in UiScenario.Until(() => c.View.List!.Entries.Any(e => e?.Name == "fresh.txt"), "The new entry")) yield return tick;
            Assert.Equal(["fresh.txt"], c.View.List!.Entries.Select(e => e?.Name));
        }
    }

    [Fact]
    public void A_restored_tab_opens_at_its_folder_and_cursor()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;
            string state = c.Session!.CaptureViewState();
            c.Workspace.Close(c.Session);

            Assert.True(c.Workspace.Open(c.Archive));
            c.Session!.RestoreViewState(state);
            foreach (bool tick in UiScenario.Until(() => c.View.List is not null, "The restored list")) yield return tick;
            Assert.Equal(ArchiveEntries.FullPathOf(c.Archive, "docs"), c.View.List!.Folder);
            Assert.Equal("a.txt", c.View.List.Current?.Name);
        }
    }

    [Fact]
    public void Right_previews_a_file_in_place_with_its_path_from_the_archive_name_and_its_status_in_the_header()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => c.View.IsPreviewing, "The preview")) yield return tick;

            // The header is the row that names the file: the tab row above it is the workspace's.
            string header = Lines(c).First(line => line.Contains("a.txt"));
            Assert.Contains(Path.Combine("src.zip", "docs", "a.txt"), header);
            Assert.Contains("3 lines", header);
            Assert.DoesNotContain("2 items", header);
            Assert.False(c.View.List!.Visible);

            Press(c, Key.Esc);
            foreach (bool tick in UiScenario.Until(() => !c.View.IsPreviewing, "The preview closed")) yield return tick;
            Assert.True(c.View.List!.Visible);
            Assert.Contains(Lines(c), line => line.Contains("src.zip › docs"));
        }
    }

    [Fact]
    public void The_hints_show_above_the_list_and_the_list_ends_above_them()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Assert.Contains("Alt+C Copy out", LastRow(c));
            Assert.True(c.View.List!.Frame.Y + c.View.List.Frame.Height <= c.View.Hints.Frame.Y);
        }
    }

    [Fact]
    public void The_status_separates_its_segments_with_commas()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("2 items, zip, 1 left out"));
        }
    }

    [Fact]
    public void Enter_on_an_entry_opens_it_read_only_and_the_read_only_mark_shows_on_its_message_line()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;

            var text = (ReadOnlyTextSession)c.Workspace.Active!;
            Assert.Equal("a.txt (src.zip)", text.TabLabel);
            foreach (bool tick in UntilShown(c, "Read-only")) yield return tick;
        }
    }

    [Fact]
    public void A_language_chosen_in_an_entrys_preview_is_taken_by_its_read_only_tab_and_followed_both_ways()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => c.View.IsPreviewing, "The preview")) yield return tick;
            FilePreview preview = c.View.Preview;
            IReadOnlyList<PaletteCommand>? shown = null;
            preview.ShowChoices = commands => shown = commands;
            BrowserView.PreviewMenuGroups(preview, []).SelectMany(group => group)
                .Single(command => command.Name == SyntaxChoices.CommandName).Execute!();
            shown!.Single(command => command.Name == "  JSON").Execute!();
            Assert.Equal("Json", preview.Area.HighlightingDefinition?.Name);

            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
            var view = (TextEditorView)((ReadOnlyTextSession)c.Workspace.Active!).View;
            Assert.Equal("Json", view.Area.HighlightingDefinition?.Name);
            Assert.Contains(view.Area.ContextMenu!.Root!.SubViews.OfType<Terminal.Gui.Views.MenuItem>(), item => item.Title == SyntaxChoices.CommandName);

            view.ShowChoices = commands => shown = commands;
            view.ChooseLanguage();
            shown!.Single(command => command.Name == "  XML").Execute!();
            Assert.Equal("XML", view.Area.HighlightingDefinition?.Name);
            foreach (bool tick in UntilShown(c, "Language of a.txt: XML.")) yield return tick;
        }
    }

    [Fact]
    public void An_entry_on_one_line_is_shown_formatted_in_its_preview()
    {
        Run(root =>
        {
            using var zip = ZipFile.Open(Path.Combine(root, "src.zip"), ZipArchiveMode.Create);
            Write(zip, "part.xml", "<a><b/></a>");
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "part.xml")) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => c.View.IsPreviewing, "The preview")) yield return tick;
            Assert.Contains("^F Find  Alt+⇧F Formatted", UiScenario.Row(c.App, c.View.Hints.FrameToScreen().Y), StringComparison.Ordinal);

            Press(c, Key.F.WithAlt.WithShift);
            foreach (bool tick in UiScenario.Until(() => c.View.Preview.Area.Text == "<a>\n  <b/>\n</a>", "The formatted entry")) yield return tick;

            Assert.Contains("formatted", c.View.Preview.StatusText());
            Assert.Contains("^F Find  Alt+⇧F Original text", UiScenario.Row(c.App, c.View.Hints.FrameToScreen().Y), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Typing_in_a_read_only_text_changes_nothing_and_Ctrl_S_saves_nothing()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;

            var session = (ReadOnlyTextSession)c.Workspace.Active!;
            var view = (TextEditorView)session.View;
            DateTime written = File.GetLastWriteTimeUtc(c.Archive);
            foreach (char ch in "zz") c.App.Keyboard.RaiseKeyDownEvent((Key)ch);
            Press(c, Key.Backspace);
            Press(c, Key.S.WithCtrl);
            for (int i = 0; i < 5; i++) yield return true;

            Assert.Equal("alpha\nbeta\n", view.Area.Text);
            Assert.False(session.IsDirty);
            Assert.DoesNotContain(Lines(c), line => line.Contains('*'));
            Assert.Equal(written, File.GetLastWriteTimeUtc(c.Archive));
        }
    }

    [Fact]
    public void The_same_entry_opened_twice_selects_its_tab_and_is_read_once()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;

            // Two Enters before the text arrives: the second one waits for the read that the first one started.
            Press(c, Key.Enter);
            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
            for (int i = 0; i < 10; i++) yield return true;

            var first = c.Workspace.Active;
            Press(c, Key.Esc);
            Press(c, Key.Enter);
            for (int i = 0; i < 10; i++) yield return true;
            Assert.Same(first, c.Workspace.Active);
            Assert.Single(c.Workspace.Sessions.OfType<ReadOnlyTextSession>());
        }
    }

    [Fact]
    public void Copy_out_without_a_split_asks_for_a_folder_and_copies_the_entry_and_reports_it()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "top.txt")) yield return tick;
            var asked = new List<string>();
            c.View.AskPath = (_, folder, _, _, done) => { asked.Add(folder); done(new(c.Destination, 0)); };
            Press(c, Key.C.WithAlt);
            foreach (bool tick in UiScenario.Until(() => LastRow(c).Contains("Copied 1 item from src.zip"), "The summary")) yield return tick;

            Assert.Equal([c.Root], asked);
            Assert.Single(Directory.GetFiles(c.Destination, "top.txt", SearchOption.AllDirectories));
            Assert.False(c.Workspace.Jobs.IsRunning);
        }
    }

    [Fact]
    public void Copy_out_with_a_split_asks_the_same_confirmation_and_copies_to_the_split_folder()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Press(c, Key.O.WithCtrl);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.TemporaryBrowser is not null, "The split")) yield return tick;
            c.Workspace.TemporaryBrowser!.List.Open(c.Destination);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.TemporaryBrowser!.Folder == c.Destination, "The split folder")) yield return tick;

            c.View.List!.SetFocus();
            foreach (bool tick in MoveTo(c.View.List, "top.txt")) yield return tick;
            Press(c, Key.C.WithAlt);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The confirmation")) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("Copy top.txt to"));
            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => Directory.GetFiles(c.Destination, "top.txt", SearchOption.AllDirectories).Length == 1, "The copy")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.False(c.View.List!.MarkedCount > 0);
        }
    }

    [Fact]
    public void A_conflict_question_of_a_copy_out_is_shown_in_the_archive_tab()
    {
        Run(MakeSource, Steps, realConflicts: true);

        IEnumerable<bool> Steps(Context c)
        {
            // The copy's place of the file is not fixed here, so both places hold a file of the same name.
            Directory.CreateDirectory(Path.Combine(c.Destination, "docs"));
            File.WriteAllText(Path.Combine(c.Destination, "a.txt"), "existing");
            File.WriteAllText(Path.Combine(c.Destination, "docs", "a.txt"), "existing");
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "a.txt")) yield return tick;
            c.View.AskPath = (_, _, _, _, done) => done(new(c.Destination, 0));
            Press(c, Key.C.WithAlt);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The conflict question")) yield return tick;

            // Esc would leave the question unanswered, and the job would wait: Enter picks the focused choice, which ends it.
            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
        }
    }

    [Fact]
    public void A_tab_closed_during_its_job_lets_the_job_finish_and_reports_it()
    {
        var gate = new ManualResetEventSlim(false);
        JobFunc job = (request, _, _, token) =>
        {
            gate.Wait(TimeSpan.FromSeconds(10), token);
            return new FileJobResult(1, 0, [], false, []);
        };
        Run(MakeSource, Steps, job);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in MoveTo(c.View.List!, "top.txt")) yield return tick;
            c.View.AskPath = (_, _, _, _, done) => done(new(c.Destination, 0));
            Press(c, Key.C.WithAlt);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Jobs.IsRunning, "The job")) yield return tick;

            c.Workspace.Close(c.Session!);
            gate.Set();
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job after the close")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => LastRow(c).Contains("Copied 1 item from src.zip"), "The summary in the browser")) yield return tick;
            Assert.Empty(c.Errors);
        }
    }

    [Fact]
    public void Alt_X_asks_for_the_whole_archive_with_the_extract_dialog()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Press(c, Key.X.WithAlt);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The extract dialog")) yield return tick;

            // Two Tabs reach the Extract button, as in the browser's extract tests; Enter on it extracts the whole archive into the archive's folder, as a
            // job of the tab.
            foreach (bool tick in UntilShown(c, "target/")) yield return tick;
            Press(c, Key.Tab);
            Press(c, Key.Tab);
            Press(c, Key.Enter);
            for (int i = 0; i < 400 && Directory.GetFiles(c.Root, "top.txt", SearchOption.AllDirectories).Length != 1; i++) yield return true;
            Assert.True(
                Directory.GetFiles(c.Root, "top.txt", SearchOption.AllDirectories).Length == 1,
                $"running {c.Workspace.Jobs.IsRunning}, errors {string.Join("; ", c.Errors)}\n" + string.Join("\n", Lines(c)));
            foreach (bool tick in UiScenario.Until(() => !c.Workspace.Jobs.IsRunning, "The job")) yield return tick;
            Assert.Empty(c.Errors);
        }
    }

    [Fact]
    public void A_docx_file_opens_as_an_archive_only_through_Open_with()
    {
        Assert.False(new ArchiveEditorFactory(new TextDisplayOptions()).Matches("report.docx"));
        Run(
            root =>
            {
                using ZipArchive zip = ZipFile.Open(Path.Combine(root, "report.docx"), ZipArchiveMode.Create);
                Write(zip, "word/document.xml", "<w/>");
            },
            Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.EditorPrompt = (editors, _, _, _) => editors.OfType<ArchiveEditorFactory>().Single();
            Assert.True(((IBrowserHost)c.Workspace).OpenWith(Path.Combine(c.Root, "report.docx"), null));
            foreach (bool tick in UiScenario.Until(() => c.Session?.ArchiveView.List?.Current is not null, "The archive")) yield return tick;
            Assert.Equal("word", c.View.List!.Current!.Name);
        }
    }

    [Fact]
    public void Left_out_entries_are_counted_in_the_status_and_listed_with_their_reason()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Assert.Equal(1, c.View.LeftOutCount);
            Assert.Contains(Lines(c), line => line.Contains("1 left out"));

            c.View.ShowLeftOut();
            foreach (bool tick in UiScenario.Until(() => Lines(c).Any(line => line.Contains("Left out")), "The problems")) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("evil"));
            Press(c, Key.Esc);
            foreach (bool tick in UiScenario.Until(() => !Lines(c).Any(line => line.Contains("Left out")), "The problems closed")) yield return tick;
        }
    }

    [Fact]
    public void A_changed_size_format_shows_in_the_archive_tab()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in EnterFolder(c, "docs")) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("a.txt") && line.Contains("11 B"));

            ((IBrowserHost)c.Workspace).SetFormats(new FileListFormats(SizeFormat.Bytes));
            foreach (bool tick in UiScenario.Until(() => Lines(c).Any(line => line.Contains("a.txt") && !line.Contains("11 B")), "The new format")) yield return tick;
            Assert.True(Lines(c).Any(line => line.Contains("a.txt") && line.Contains("11│")), string.Join("\n", Lines(c)));
        }
    }

    [Fact]
    public void Enter_on_an_archive_in_the_browser_opens_its_tab()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            foreach (bool tick in UiScenario.Until(() => c.Browser.List.Folder == c.Root && !c.Browser.List.IsLoading, "The browser")) yield return tick;
            foreach (bool tick in MoveTo(c.Browser.List, "src.zip")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => c.Workspace.Active is ArchiveSession, "The archive tab")) yield return tick;
            Assert.Equal(c.Archive, c.Workspace.Active!.Path);
        }
    }
}
