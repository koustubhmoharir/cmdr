using System.Collections.Concurrent;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>Unblock in the browser, with the blocked files and the unblocking faked, as only Windows has them.</summary>
public sealed partial class BrowserViewTests
{
    private const string UnblockName = "Unblock";

    // The names of the blocked files, and the files the command asked to unblock. A name with a problem stays blocked.
    private sealed class FakeMarks
    {
        public ConcurrentDictionary<string, bool> Blocked { get; } = new();
        public ConcurrentQueue<string> Asked { get; } = new();
        public Dictionary<string, string> Problems { get; } = [];

        public void Put(Harness h, params string[] blocked)
        {
            foreach (string name in blocked) Blocked[name] = true;
            h.Browser.ReadDetails = entry => new FileDetails(null, null, entry.IsFolder ? null : Blocked.ContainsKey(entry.Name));
            h.Browser.UnblockFile = path =>
            {
                string name = System.IO.Path.GetFileName(path);
                Asked.Enqueue(name);
                if (Problems.TryGetValue(name, out string? problem)) return problem;
                Blocked.TryRemove(name, out _);
                return null;
            };
        }
    }

    private static IEnumerable<bool> DetailsRead(Harness h) =>
        WaitFor(() => h.List.Entries.Count > 0 && h.List.Entries.All(entry => entry is null || entry.Details is not null), "The details");

    private static IEnumerable<string> ItemMenuNames(Harness h) => Menu(h, Key.F10).SelectMany(group => group.Split(" | "));

    private static void RunUnblock(Harness h) => PaletteOf(h).Single(command => command.Name == UnblockName).Execute!();

    [Fact]
    public void Unblock_is_offered_only_for_a_blocked_file_in_a_menu_that_fits()
    {
        var marks = new FakeMarks();
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.zip"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body, height: 24, prepare: h => marks.Put(h, "a.zip"));

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in DetailsRead(h)) yield return tick;
            Assert.Equal("a.zip", h.List.Current?.Name);
            // The real menu is measured first, since reading a menu's names replaces the way it is shown.
            AssertFits(h, Key.F10);
            yield return true;
            Assert.Contains("Rename… | Extract… | Unblock | Delete", Menu(h, Key.F10)[1]);
            Assert.Contains(PaletteOf(h), command => command.Name == UnblockName);

            CursorTo(h, "b.txt");
            Assert.DoesNotContain(UnblockName, ItemMenuNames(h));
            Assert.DoesNotContain(PaletteOf(h), command => command.Name == UnblockName);
        }
    }

    [Fact]
    public void The_temporary_browser_has_no_Unblock()
    {
        var marks = new FakeMarks();
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.exe")), Body, prepare: h =>
        {
            h.Browser.IsTemporary = true;
            marks.Put(h, "a.exe");
        });

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in DetailsRead(h)) yield return tick;
            Assert.DoesNotContain(UnblockName, ItemMenuNames(h));
            Assert.DoesNotContain(PaletteOf(h), command => command.Name == UnblockName);
        }
    }

    [Fact]
    public void Unblock_acts_on_the_marked_blocked_files_skips_folders_and_keeps_the_marks_and_cursor()
    {
        var marks = new FakeMarks();
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "docs"));
            foreach (string name in new[] { "a.exe", "b.txt", "c.exe" }) Touch(System.IO.Path.Combine(root, name));
        }, Body, prepare: h => marks.Put(h, "a.exe", "c.exe"));

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in DetailsRead(h)) yield return tick;
            Press(h, Key.A.WithCtrl);
            CursorTo(h, "c.exe");
            RunUnblock(h);
            foreach (bool tick in WaitFor(() => h.Host.Info.Count > 0 && !h.List.Entries.Any(entry => entry?.Details?.IsBlocked == true), "Unblocked")) yield return tick;

            Assert.Equal(["a.exe", "c.exe"], marks.Asked.Order(StringComparer.Ordinal));
            Assert.Equal("Unblocked 2 files.", h.Host.Info[^1]);
            Assert.Empty(h.Host.Errors);
            Assert.Equal(4, h.List.MarkedCount);
            Assert.Equal("c.exe", h.List.Current?.Name);
            Assert.DoesNotContain(UnblockName, ItemMenuNames(h));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Unblock_in_a_find_reads_the_details_of_the_results_again(bool content)
    {
        var marks = new FakeMarks();
        Scenario(root => Touch(System.IO.Path.Combine(root, "x.exe")), Body, prepare: h => marks.Put(h, "x.exe"));

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, content ? Key.F.WithAlt : Key.F.WithCtrl);
            Type(h, content ? "text" : "x");
            if (content) Press(h, Key.Enter);
            foreach (bool tick in Settled(h)) yield return tick;
            Press(h, content ? Key.CursorDown : Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.Current?.Details?.IsBlocked == true, "The blocked result")) yield return tick;

            RunUnblock(h);
            foreach (bool tick in WaitFor(() => h.Host.Info.Count > 0 && h.List.Current?.Details?.IsBlocked == false, "Unblocked")) yield return tick;
            Assert.Equal("Unblocked x.exe.", h.Host.Info[^1]);
            Assert.True(h.List.IsSearching);
        }
    }

    [Fact]
    public void The_files_that_could_not_be_unblocked_are_listed_with_their_reasons()
    {
        var marks = new FakeMarks();
        string[] names = [.. Enumerable.Range(1, 8).Select(number => $"f{number}.exe")];
        foreach (string name in names.Skip(1)) marks.Problems[name] = "is read-only";
        Scenario(root =>
        {
            foreach (string name in names) Touch(System.IO.Path.Combine(root, name));
        }, Body, prepare: h => marks.Put(h, names));

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in DetailsRead(h)) yield return tick;
            Press(h, Key.A.WithCtrl);
            RunUnblock(h);
            foreach (bool tick in WaitFor(() => h.Host.Errors.Count > 0, "The error")) yield return tick;

            string[] listed = [.. names.Skip(1).Take(5).Select(name => $"{name}: is read-only")];
            Assert.Equal(string.Join('\n', ["Unblocked 1 file. Could not unblock:", .. listed, "and 2 more"]), Assert.Single(h.Host.Errors));
            Assert.Empty(h.Host.Info);
        }
    }
}
