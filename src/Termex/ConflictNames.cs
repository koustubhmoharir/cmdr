using Shared.Core;

namespace Termex;

internal static class ConflictNames
{
    internal static string WithSuffix(string name, string suffix, bool folder)
    {
        int dot = name.LastIndexOf('.');
        string extension = folder || dot <= 0 ? "" : name[dot..];
        return name[..(name.Length - extension.Length)] + suffix + extension;
    }

    internal static bool ValidLeaf(string name) => FileOperations.CheckName(name) is null;

    internal static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    internal static string? Validate(ConflictBatch batch, IReadOnlyList<FileConflict> items, bool existing,
        IReadOnlyDictionary<string, ConflictDecision> assigned, IReadOnlyList<string> names, bool checkDisk = true)
    {
        var comparer = PathComparison.Comparer;
        var used = new HashSet<string>(batch.ReservedTargets.Select(Path.GetFullPath), comparer);
        var selected = new HashSet<string>(items.Select(i => i.Source), comparer);
        var bySource = batch.Items.GroupBy(i => i.Source, comparer).ToDictionary(g => g.Key, g => g.First(), comparer);
        foreach (var pair in assigned)
        {
            if (selected.Contains(pair.Key) || pair.Value.Name is null) continue;
            if (bySource.TryGetValue(pair.Key, out FileConflict? item))
                used.Add(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(item.Target)!, pair.Value.Name)));
        }
        for (int i = 0; i < items.Count; i++)
        {
            if (!ValidLeaf(names[i])) return "Enter a valid file or folder name.";
            string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(items[i].Target)!, names[i]));
            if (!used.Add(path) || (checkDisk && Exists(path))) return $"Name already exists or is reserved: {names[i]}";
        }
        return null;
    }

    internal static string Suggest(ConflictBatch batch, FileConflict item, bool existing, IReadOnlyDictionary<string, ConflictDecision> assigned)
    {
        string original = Path.GetFileName(item.Target);
        bool folder = existing ? item.TargetIsFolder : item.SourceIsFolder;
        return WithSuffix(original, existing ? "_bkp" : "_new", folder);
    }
}
