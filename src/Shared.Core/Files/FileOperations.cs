using System.Security;

namespace Shared.Core;

/// <summary>
/// Creates, renames and deletes files and folders for the file browser. Each operation checks first and refuses rather than
/// overwrite or merge. A link is changed itself and never its target, including a link to a folder, a broken link, and a link inside
/// a deleted folder. Every expected failure is a <see cref="FileOperationException"/> with a message for the user.
/// </summary>
public static class FileOperations
{
    private static readonly char[] TrailingSeparators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
    private static readonly char[] WindowsForbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> ReservedDeviceNames = BuildReservedDeviceNames();

    /// <summary>A test hook: told of the new path between the checks of a rename and the rename.</summary>
    internal static readonly AsyncLocal<Action<string>?> BeforeRename = new();

    /// <summary>What a path names when it exists: a link, a folder, or a file. A link to a folder is both a link and a folder.</summary>
    private readonly record struct Item(bool IsLink, bool IsFolder);

    /// <summary>
    /// Checks that <paramref name="name"/> can be the name of one file or folder on this system. On Windows the Windows rules apply,
    /// because Windows silently changes or redirects some names.
    /// </summary>
    /// <param name="name">The name to check. It is not a path.</param>
    /// <returns>Null when the name is usable, otherwise a message for the user.</returns>
    public static string? CheckName(string name) => CheckName(name, OperatingSystem.IsWindows());

    /// <summary>
    /// Creates a new folder named <paramref name="name"/> inside <paramref name="parent"/>. Missing parents are not created.
    /// </summary>
    /// <returns>The full path of the new folder.</returns>
    /// <exception cref="FileOperationException">
    /// The name is not usable, the parent is not an existing folder, something already has the name, or the folder cannot be created.
    /// </exception>
    public static string CreateFolder(string parent, string name)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(name);

        try
        {
            string? problem = CheckName(name);
            if (problem is not null)
            {
                throw new FileOperationException(problem) { Path = parent };
            }

            if (!Directory.Exists(parent))
            {
                throw new FileOperationException($"Cannot create '{name}' because the folder '{parent}' does not exist.") { Path = parent };
            }

            string target = Path.Join(Path.GetFullPath(parent), name);
            if (Probe(target) is not null)
            {
                throw new FileOperationException($"Cannot create '{name}' because '{target}' already exists.") { Path = target };
            }

            UnixOwnership.CreateDirectory(target);
            return target;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            throw Failure("create folder", Path.Join(parent, name), ex);
        }
    }

    /// <summary>Creates a file or folder at a full path, optionally creating missing parent folders.</summary>
    /// <exception cref="FileOperationException">The path is invalid, already occupied, or cannot be created.</exception>
    public static string CreateItem(string path, bool isFolder, bool createParents)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            string full = ValidateCreateItem(path, createParents);
            string parent = Path.GetDirectoryName(full)!;
            if (createParents && !Directory.Exists(parent))
            {
                UnixOwnership.CreateDirectory(parent);
            }

            if (isFolder) return CreateFolder(parent, Path.GetFileName(full));

            using var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            UnixOwnership.GiveNewFileAway(stream.SafeFileHandle, parent);
            return full;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            throw Failure("create", path, ex);
        }
    }

    // Check the whole path before creating anything, including broken links and non-directory parents.
    private static string ValidateCreateItem(string path, bool createParents)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new FileOperationException($"Cannot create '{path}' because the path is not fully qualified.") { Path = path };
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string root = Path.GetPathRoot(full)!;
        string[] parts = full[root.Length..].Split(TrailingSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new FileOperationException($"Cannot create '{path}' because it is a root folder.") { Path = path };
        foreach (string part in parts)
        {
            string? problem = CheckName(part);
            if (problem is not null) throw new FileOperationException(problem) { Path = path };
        }

        string current = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            current = Path.Join(current, parts[i]);
            Item? item = Probe(current);
            if (item is null && createParents) break;
            if (item is null)
                throw new FileOperationException($"Cannot create '{path}' because '{current}' does not exist.") { Path = current };
            if (!item.Value.IsFolder)
                throw new FileOperationException($"Cannot create '{path}' because '{current}' is not a folder.") { Path = current };
        }

        return full;
    }

    /// <summary>
    /// Renames the file, folder or link at <paramref name="path"/> to <paramref name="newName"/>, in the same folder. A link is renamed
    /// itself. Nothing is overwritten: an existing item with the new name, even an empty folder or a broken link, is an error. A change
    /// of letter case alone is allowed on a case-insensitive file system.
    /// </summary>
    /// <returns>The full path of the item after the rename. The same name gives back the path without any change.</returns>
    /// <exception cref="FileOperationException">
    /// The path is a root, the item is missing, the name is not usable or already taken, or the rename fails.
    /// </exception>
    public static string Rename(string path, string newName)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(newName);

        try
        {
            string full = WithoutTrailingSeparators(path, "rename");
            string? problem = CheckName(newName);
            if (problem is not null)
            {
                throw new FileOperationException(problem) { Path = full };
            }

            Item source = Probe(full) ?? throw Missing(full, "rename");
            string parent = Path.GetDirectoryName(full)!;
            string oldName = Path.GetFileName(full);
            if (string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                return full;
            }

            string target = Path.Join(parent, newName);
            bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);

            // On a case-insensitive file system the new name finds the item itself. That is not a clash when the only
            // entry with the new spelling is absent, so a case-only change is allowed then.
            bool clash = Probe(target) is not null && !(caseOnly && !HasEntryNamed(parent, newName));
            if (clash)
            {
                throw Collision(oldName, newName, parent, target);
            }

            BeforeRename.Value?.Invoke(target);

            // The check above can be out of date, so the rename itself refuses to replace. A change of case that found the item
            // itself cannot be asked to: the name is taken, by the item.
            if (!OperatingSystem.IsLinux() || (caseOnly && Probe(target) is not null && !HasEntryNamed(parent, newName)))
            {
                Move(full, target, source);
                return target;
            }

            switch (FileJobRun.TryRename(full, target, replace: false))
            {
                case FileJobRun.RenameOutcome.Taken:
                    throw Collision(oldName, newName, parent, target);
                case FileJobRun.RenameOutcome.CrossDevice:
                    throw new IOException($"'{newName}' is on another file system.");
            }

            return target;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            throw Failure("rename", path, ex);
        }
    }

    private static FileOperationException Collision(string oldName, string newName, string parent, string target) =>
        new($"Cannot rename '{oldName}' to '{newName}' because '{newName}' already exists in '{parent}'.")
        {
            Path = target,
            IsRenameCollision = true,
        };

    /// <summary>
    /// Deletes the file or link at <paramref name="path"/>, or the folder with everything in it. A link is removed without touching its
    /// target, and links inside a deleted folder are removed without touching what they point to.
    /// </summary>
    /// <exception cref="FileOperationException">The path is a root, the item is missing, or part of it cannot be deleted.</exception>
    public static void Delete(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            string full = WithoutTrailingSeparators(path, "delete");
            Item item = Probe(full) ?? throw Missing(full, "delete");

            if (item.IsLink)
            {
                // Windows removes a link to a folder with RemoveDirectory, which leaves the target alone. Linux unlinks any link.
                if (item.IsFolder && OperatingSystem.IsWindows())
                {
                    Directory.Delete(full, recursive: false);
                }
                else
                {
                    File.Delete(full);
                }
            }
            else if (item.IsFolder)
            {
                Directory.Delete(full, recursive: true);
            }
            else
            {
                File.Delete(full);
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            throw Failure("delete", path, ex);
        }
    }

    /// <summary>
    /// The name check with the Windows rules chosen by <paramref name="windows"/>. Testable on any system. Without the Windows rules the
    /// check is the same on every system: only <c>/</c> and the NUL character are refused, besides the empty name, <c>.</c> and <c>..</c>.
    /// </summary>
    internal static string? CheckName(string name, bool windows)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (string.IsNullOrWhiteSpace(name))
        {
            return "The name is empty.";
        }

        if (name == "." || name == "..")
        {
            return $"'{name}' cannot be used as a name.";
        }

        if (name.Contains('/') || (windows && name.Contains('\\')))
        {
            return $"The name '{name}' cannot contain a folder separator.";
        }

        if (name.Contains('\0'))
        {
            return $"The name '{name}' contains a character that is not allowed.";
        }

        return windows ? CheckWindowsName(name) : null;
    }

    private static string? CheckWindowsName(string name)
    {
        if (name.IndexOfAny(WindowsForbidden) >= 0 || name.Any(c => c < 32))
        {
            return $"The name '{name}' contains a character that Windows does not allow.";
        }

        // Windows drops a trailing space or dot, so the item would get a different name than the one asked for.
        if (name[^1] == ' ' || name[^1] == '.')
        {
            return $"The name '{name}' cannot end with a space or a dot on Windows.";
        }

        int dot = name.IndexOf('.');
        string baseName = (dot >= 0 ? name[..dot] : name).TrimEnd(' ');
        if (ReservedDeviceNames.Contains(baseName))
        {
            return $"'{name}' is a device name that Windows reserves.";
        }

        return null;
    }

    private static HashSet<string> BuildReservedDeviceNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL" };
        for (int i = 0; i <= 9; i++)
        {
            names.Add("COM" + i);
            names.Add("LPT" + i);
        }

        foreach (char superscript in "¹²³")
        {
            names.Add("COM" + superscript);
            names.Add("LPT" + superscript);
        }

        return names;
    }

    /// <summary>
    /// The full path without trailing separators. A root is refused, because it cannot be renamed or deleted. So is a path whose last part
    /// is not the name of the item it resolves to: <c>..</c>, or on Windows a name that ends with a dot or a space, which Windows
    /// programs drop, so that <c>foo.</c> would delete the <c>foo</c> next to it.
    /// </summary>
    private static string WithoutTrailingSeparators(string path, string action)
    {
        string trimmed = Path.GetFullPath(path).TrimEnd(TrailingSeparators);
        if (trimmed.Length == 0 || Path.GetPathRoot(trimmed) == trimmed)
        {
            throw new FileOperationException($"Cannot {action} '{path}' because it is a drive or the root folder.") { Path = path };
        }

        string written = Path.GetFileName(path.TrimEnd(TrailingSeparators));
        if (!string.Equals(written, Path.GetFileName(trimmed), StringComparison.Ordinal))
        {
            throw new FileOperationException($"Cannot {action} '{path}' because its name is read as '{trimmed}'.") { Path = path };
        }

        return trimmed;
    }

    /// <summary>What the path names, or null when nothing is there. A broken link is there.</summary>
    private static Item? Probe(string path)
    {
        bool link = IsLink(path);
        bool folder = Directory.Exists(path);
        if (!link && !folder && !File.Exists(path))
        {
            return null;
        }

        return new Item(link, folder);
    }

    /// <summary>True when the path is a link, whether or not its target exists.</summary>
    private static bool IsLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }

    private static bool HasEntryNamed(string folder, string name)
    {
        return FolderListing.Names(folder).Contains(name, StringComparer.Ordinal);
    }

    /// <summary>
    /// Moves an item whose new name differs only in letter case, which .NET moves in place, or, on systems other than Linux, is
    /// known to be free. A link is moved itself, never its target. A link to a folder is
    /// moved with the folder call, because the file call does not see a folder through a link.
    /// </summary>
    private static void Move(string from, string to, Item item)
    {
        if (item.IsFolder)
        {
            Directory.Move(from, to);
        }
        else
        {
            File.Move(from, to, overwrite: false);
        }
    }

    private static FileOperationException Missing(string full, string action) =>
        new($"Cannot {action} '{full}' because it does not exist.") { Path = full };

    private static FileOperationException Failure(string action, string path, Exception ex)
    {
        return new FileOperationException($"Cannot {action} '{path}': {ex.Message}", ex) { Path = path };
    }
}
