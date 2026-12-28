using System.Text.Json;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

public class LayoutStoreTests
{
    [Fact]
    public void RoundTripKeepsEveryField()
    {
        using var folder = new TempFolder();
        string storePath = Path.Combine(folder.Path, "layouts.json");
        string file = Path.Combine(folder.Path, "data.csv");
        var widths = new Dictionary<int, int> { [0] = 12, [3] = 40 };

        var store = LayoutStore.Load(storePath);
        store.Remember(file, new StoredLayout(';', 3, false, 2, widths));

        Assert.Null(store.LastError);
        StoredLayout found = LayoutStore.Load(storePath).Find(file)!;
        Assert.NotNull(found);
        Assert.Equal(';', found.Delimiter);
        Assert.Equal(3, found.SkipLines);
        Assert.False(found.HasHeader);
        Assert.Equal(2, found.FrozenColumns);
        Assert.Equal(2, found.ColumnWidths.Count);
        Assert.Equal(12, found.ColumnWidths[0]);
        Assert.Equal(40, found.ColumnWidths[3]);
    }

    [Fact]
    public void FindReturnsNullForAnUnknownFile()
    {
        using var folder = new TempFolder();
        var store = LayoutStore.Load(Path.Combine(folder.Path, "layouts.json"));

        Assert.Null(store.Find(Path.Combine(folder.Path, "unknown.csv")));
    }

    [Fact]
    public void TabDelimiterRoundTrips()
    {
        using var folder = new TempFolder();
        string storePath = Path.Combine(folder.Path, "layouts.json");
        string file = Path.Combine(folder.Path, "data.tsv");

        LayoutStore.Load(storePath).Remember(file, new StoredLayout('\t', 0, true, 0, new Dictionary<int, int>()));

        Assert.Contains("\"delimiter\": \"\\t\"", File.ReadAllText(storePath));
        Assert.Equal('\t', LayoutStore.Load(storePath).Find(file)!.Delimiter);
    }

    [Fact]
    public void MostRecentFirstAndAtMost200Entries()
    {
        using var folder = new TempFolder();
        string storePath = Path.Combine(folder.Path, "layouts.json");
        var store = LayoutStore.Load(storePath);
        string first = Path.Combine(folder.Path, "file0.csv");

        for (int i = 0; i < LayoutStore.MaxEntries; i++)
        {
            store.Remember(Path.Combine(folder.Path, $"file{i}.csv"), Stored());
        }
        // Remembering file0 again moves it to the front, so file1 is now the oldest.
        store.Remember(first, Stored(skip: 1));
        store.Remember(Path.Combine(folder.Path, "file200.csv"), Stored());

        Assert.Null(store.LastError);
        LayoutStore reloaded = LayoutStore.Load(storePath);
        Assert.Null(reloaded.Find(Path.Combine(folder.Path, "file1.csv")));
        Assert.NotNull(reloaded.Find(Path.Combine(folder.Path, "file2.csv")));
        Assert.Equal(1, reloaded.Find(first)!.SkipLines);
        Assert.NotNull(reloaded.Find(Path.Combine(folder.Path, "file200.csv")));
    }

    [Fact]
    public void CorruptFileLoadsEmptyAndIsReplacedOnSave()
    {
        using var folder = new TempFolder();
        string storePath = Path.Combine(folder.Path, "layouts.json");
        File.WriteAllText(storePath, "{ not json");
        string file = Path.Combine(folder.Path, "data.csv");

        var store = LayoutStore.Load(storePath);
        Assert.Null(store.Find(file));

        store.Remember(file, Stored(skip: 2));

        Assert.Null(store.LastError);
        Assert.Equal(2, LayoutStore.Load(storePath).Find(file)!.SkipLines);
    }

    [Fact]
    public void EntryWithNegativeSkipIsDropped()
    {
        using var folder = new TempFolder();
        string storePath = Path.Combine(folder.Path, "layouts.json");
        string bad = Path.Combine(folder.Path, "bad.csv");
        string good = Path.Combine(folder.Path, "good.csv");
        File.WriteAllText(storePath, $$"""
            {
              "layouts": [
                { "path": {{JsonSerializer.Serialize(bad)}}, "delimiter": ",", "skipLines": -1, "hasHeader": true, "frozenColumns": 0, "columnWidths": {} },
                { "path": {{JsonSerializer.Serialize(good)}}, "delimiter": ";", "skipLines": 0, "hasHeader": true, "frozenColumns": 0, "columnWidths": {} }
              ]
            }
            """);

        var store = LayoutStore.Load(storePath);

        Assert.Null(store.Find(bad));
        Assert.Equal(';', store.Find(good)!.Delimiter);
    }

    [Fact]
    public void RememberIntoAnUnwritableLocationSetsLastErrorAndDoesNotThrow()
    {
        using var folder = new TempFolder();
        // A regular file where the store's folder should be: no user, root included, can create a folder there.
        File.WriteAllText(Path.Combine(folder.Path, "blocker"), "x");
        string storePath = Path.Combine(folder.Path, "blocker", "layouts.json");
        string file = Path.Combine(folder.Path, "data.csv");
        var store = LayoutStore.Load(storePath);

        store.Remember(file, Stored());

        Assert.NotNull(store.LastError);
        Assert.NotNull(store.Find(file));
    }

    [Fact]
    public void Remember_KeepsWhatAnotherInstanceSaved()
    {
        using var dir = new TempFolder();
        string store = System.IO.Path.Combine(dir.Path, "layouts.json");
        string one = System.IO.Path.Combine(dir.Path, "one.csv");
        string two = System.IO.Path.Combine(dir.Path, "two.csv");
        LayoutStore first = LayoutStore.Load(store);
        LayoutStore second = LayoutStore.Load(store);

        first.Remember(one, Stored(1));
        second.Remember(two, Stored(2));

        LayoutStore stored = LayoutStore.Load(store);
        Assert.Equal(1, stored.Find(one)?.SkipLines);
        Assert.Equal(2, stored.Find(two)?.SkipLines);
        Assert.Equal(1, second.Find(one)?.SkipLines);
    }

    private static StoredLayout Stored(int skip = 0) =>
        new(',', skip, true, 0, new Dictionary<int, int>());

    // A folder that is deleted when disposed.
    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "csvedit-layouts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
