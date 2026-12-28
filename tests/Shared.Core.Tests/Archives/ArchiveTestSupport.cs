using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Shared.Core;
using Shared.Core.Tests.Files;

namespace Shared.Core.Tests.Archives;

/// <summary>Builds zip archives in code, with any name, mode or kind of entry, including hostile ones.</summary>
internal sealed class ZipBuilder
{
    private const uint TypeRegular = 0x8000;
    private const uint TypeDirectory = 0x4000;
    private const uint TypeLink = 0xA000;

    private readonly List<(string Name, byte[] Data, int Attributes, DateTimeOffset? Time)> _entries = [];

    /// <summary>A regular file with the given unix mode. Mode 0 writes no mode at all, which the reader reads as unknown.</summary>
    public ZipBuilder File(string name, string text, uint mode = 0x1A4, DateTimeOffset? time = null) =>
        Bytes(name, Encoding.UTF8.GetBytes(text), mode, time);

    public ZipBuilder Bytes(string name, byte[] data, uint mode = 0x1A4, DateTimeOffset? time = null) =>
        Add(name, data, Attributes(TypeRegular, mode), time);

    /// <summary>A folder; the name gets a trailing slash, as zip tools write it.</summary>
    public ZipBuilder Dir(string name, uint mode = 0x1ED, DateTimeOffset? time = null) =>
        Add(name.EndsWith('/') ? name : name + "/", [], Attributes(TypeDirectory, mode), time);

    /// <summary>A symbolic link whose content is the target text.</summary>
    public ZipBuilder Link(string name, string target) =>
        Add(name, Encoding.UTF8.GetBytes(target), Attributes(TypeLink, 0x1FF), null);

    /// <summary>An entry with raw external attributes, for kinds the builder does not name.</summary>
    public ZipBuilder Raw(string name, byte[] data, int attributes) => Add(name, data, attributes, null);

    public ZipBuilder Add(string name, byte[] data, int attributes, DateTimeOffset? time)
    {
        _entries.Add((name, data, attributes, time));
        return this;
    }

    /// <summary>Writes the archive. Content is stored without compression unless <paramref name="compress"/> is set, so that a test can patch bytes.</summary>
    public void WriteTo(string path, bool compress = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, data, attributes, time) in _entries)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
            entry.ExternalAttributes = attributes;
            if (time is { } stamp)
            {
                entry.LastWriteTime = stamp;
            }

            using Stream content = entry.Open();
            content.Write(data);
        }
    }

    private static int Attributes(uint type, uint mode) => unchecked((int)((type | mode) << 16));
}

/// <summary>Builds tar archives, plain or gzipped, with any entry kind.</summary>
internal sealed class TarBuilder
{
    private readonly List<TarEntry> _entries = [];

    public TarBuilder File(string name, string text, UnixFileMode mode = (UnixFileMode)0x1A4, DateTimeOffset? time = null) =>
        Bytes(name, Encoding.UTF8.GetBytes(text), mode, time);

    public TarBuilder Bytes(string name, byte[] data, UnixFileMode mode = (UnixFileMode)0x1A4, DateTimeOffset? time = null)
    {
        var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
        {
            DataStream = new MemoryStream(data),
            Mode = mode,
            ModificationTime = time ?? new DateTimeOffset(2020, 1, 2, 3, 4, 6, TimeSpan.Zero),
        };
        return Add(entry);
    }

    public TarBuilder Dir(string name, UnixFileMode mode = (UnixFileMode)0x1ED, DateTimeOffset? time = null) =>
        Add(new PaxTarEntry(TarEntryType.Directory, name)
        {
            Mode = mode,
            ModificationTime = time ?? new DateTimeOffset(2020, 1, 2, 3, 4, 6, TimeSpan.Zero),
        });

    public TarBuilder Link(string name, string target) =>
        Add(new PaxTarEntry(TarEntryType.SymbolicLink, name) { LinkName = target, Mode = (UnixFileMode)0x1FF });

    public TarBuilder Hard(string name, string target) =>
        Add(new PaxTarEntry(TarEntryType.HardLink, name) { LinkName = target });

    public TarBuilder Other(TarEntryType type, string name) => Add(new PaxTarEntry(type, name));

    public TarBuilder Add(TarEntry entry)
    {
        _entries.Add(entry);
        return this;
    }

    public void WriteTo(string path, bool gzip)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        Stream output = gzip ? new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true) : file;
        using (var tar = new TarWriter(output, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (TarEntry entry in _entries)
            {
                tar.WriteEntry(entry);
            }
        }

        if (gzip)
        {
            output.Dispose();
        }
    }
}

/// <summary>Patches the bytes of an archive that a test has written, to make a damaged or lying one.</summary>
internal static class ArchiveBytes
{
    /// <summary>Replaces the first occurrence of a marker with another of the same length. The marker must be there.</summary>
    public static void Replace(string path, string from, string to)
    {
        byte[] bytes = File.ReadAllBytes(path);
        byte[] needle = Encoding.ASCII.GetBytes(from);
        byte[] value = Encoding.ASCII.GetBytes(to);
        Assert.Equal(needle.Length, value.Length);
        int at = IndexOf(bytes, needle);
        Assert.True(at >= 0, $"The marker '{from}' is not in the archive.");
        value.CopyTo(bytes, at);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Changes a 16-bit field of a zip's central directory record for the named entry. The offset is the field's place in the record.</summary>
    public static void PatchCentral16(string path, string entryName, int offset, ushort value) =>
        PatchCentral(path, entryName, offset, 2, value);

    /// <summary>Changes a 32-bit field of a zip's central directory record for the named entry. The uncompressed size is at offset 24.</summary>
    public static void PatchCentral32(string path, string entryName, int offset, uint value) =>
        PatchCentral(path, entryName, offset, 4, value);

    private static void PatchCentral(string path, string entryName, int offset, int width, uint value)
    {
        byte[] bytes = File.ReadAllBytes(path);
        byte[] signature = [0x50, 0x4B, 0x01, 0x02];
        for (int at = 0; at + 46 <= bytes.Length; at++)
        {
            if (!bytes.AsSpan(at, 4).SequenceEqual(signature))
            {
                continue;
            }

            int nameLength = BitConverter.ToUInt16(bytes, at + 28);
            string name = Encoding.UTF8.GetString(bytes, at + 46, nameLength);
            if (name != entryName)
            {
                continue;
            }

            for (int i = 0; i < width; i++)
            {
                bytes[at + offset + i] = (byte)(value >> (8 * i));
            }

            File.WriteAllBytes(path, bytes);
            return;
        }

        throw new InvalidOperationException($"No central record for '{entryName}'.");
    }

    /// <summary>Inverts one byte, counted back from the end of the file, so that a gzip trailer can be made wrong.</summary>
    public static void FlipFromEnd(string path, int fromEnd)
    {
        byte[] bytes = File.ReadAllBytes(path);
        bytes[bytes.Length - fromEnd] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= haystack.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>Copies entries out of an open archive through the extract job, as the archive tab does.</summary>
internal static class Selections
{
    /// <summary>Selects the paths below a base folder of the document, and extracts them into the target.</summary>
    public static FileJobResult Copy(
        ArchiveDocument document,
        string baseFolder,
        string[] paths,
        string target,
        IFileJobHost? host = null,
        CancellationToken token = default)
    {
        ArchiveSelection selection = document.Listing.Select(baseFolder, paths);
        var request = new FileJobRequest(FileJobKind.Extract, [document.Path], target)
        {
            Extract = new ExtractOptions(ArchiveLayout.AsIs, null) { Selection = selection },
        };
        return FileJob.Run(request, host ?? new ScriptedHost(), new FileJobProgress(), token);
    }
}

/// <summary>The umask of this process, as a new file gets it. Read from a probe file made with a full creation mode, since the value cannot be asked for directly.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
internal static class Umask
{
    public static UnixFileMode Allowed
    {
        get
        {
            using var here = new Work();
            string probe = here.At("probe");
            using (new FileStream(probe, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = (UnixFileMode)0x1FF }))
            {
            }

            return File.GetUnixFileMode(probe) & (UnixFileMode)0x1FF;
        }
    }
}

/// <summary>
/// Writes zip files byte by byte, so that a test can make the layouts that the library does not: a prefix before the first entry, a data
/// descriptor, an unknown extra field, comments and names that are not UTF-8. Entries are stored, with their CRC-32.
/// </summary>
internal sealed class RawZip
{
    private readonly List<RawEntry> _entries = [];
    private int _prefix;
    private string _comment = string.Empty;

    private sealed record RawEntry(byte[] Name, byte[] Data, byte[] Extra, byte[] Comment, bool Descriptor, bool Utf8, bool WideDescriptor);

    /// <summary>
    /// Adds an entry. A name that is not UTF-8 is written in the given encoding, without the UTF-8 flag. A wide descriptor has 64-bit sizes,
    /// as writers of large entries use, and its local header has no sizes.
    /// </summary>
    public RawZip Add(string name, string text, byte[]? extra = null, string? comment = null, bool descriptor = false, Encoding? encoding = null, bool wideDescriptor = false)
    {
        Encoding names = encoding ?? Encoding.UTF8;
        _entries.Add(new RawEntry(
            names.GetBytes(name),
            Encoding.UTF8.GetBytes(text),
            extra ?? [],
            Encoding.UTF8.GetBytes(comment ?? string.Empty),
            descriptor,
            Utf8: names == Encoding.UTF8,
            WideDescriptor: wideDescriptor));
        return this;
    }

    /// <summary>Puts junk bytes before the first entry, and counts the offsets from them, as a self-extracting archive does.</summary>
    public RawZip WithPrefix(int length)
    {
        _prefix = length;
        return this;
    }

    /// <summary>The comment of the archive.</summary>
    public RawZip WithComment(string comment)
    {
        _comment = comment;
        return this;
    }

    public void WriteTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new List<byte>();
        bytes.AddRange(new byte[_prefix]);
        var central = new List<byte>();
        foreach (RawEntry entry in _entries)
        {
            uint crc = ArchiveCrc32.Finish(ArchiveCrc32.Update(ArchiveCrc32.Initial, entry.Data));
            ushort flags = (ushort)((entry.Descriptor ? 8 : 0) | (entry.Utf8 ? 0x800 : 0));
            int offset = bytes.Count;
            var local = new List<byte>();
            Put32(local, 0x04034B50);
            Put16(local, 20);
            Put16(local, flags);
            Put16(local, 0);
            Put16(local, 0);
            Put16(local, 0x21);
            Put32(local, entry.Descriptor ? 0 : crc);
            Put32(local, entry.Descriptor ? 0 : (uint)entry.Data.Length);
            Put32(local, entry.Descriptor ? 0 : (uint)entry.Data.Length);
            Put16(local, (ushort)entry.Name.Length);
            Put16(local, (ushort)entry.Extra.Length);
            local.AddRange(entry.Name);
            local.AddRange(entry.Extra);
            local.AddRange(entry.Data);
            if (entry.Descriptor)
            {
                Put32(local, 0x08074B50);
                Put32(local, crc);
                if (entry.WideDescriptor)
                {
                    Put64(local, (ulong)entry.Data.Length);
                    Put64(local, (ulong)entry.Data.Length);
                }
                else
                {
                    Put32(local, (uint)entry.Data.Length);
                    Put32(local, (uint)entry.Data.Length);
                }
            }

            bytes.AddRange(local);
            Put32(central, 0x02014B50);
            Put16(central, 0x314);
            Put16(central, 20);
            Put16(central, flags);
            Put16(central, 0);
            Put16(central, 0);
            Put16(central, 0x21);
            Put32(central, crc);
            Put32(central, (uint)entry.Data.Length);
            Put32(central, (uint)entry.Data.Length);
            Put16(central, (ushort)entry.Name.Length);
            Put16(central, (ushort)entry.Extra.Length);
            Put16(central, (ushort)entry.Comment.Length);
            Put16(central, 0);
            Put16(central, 0);
            Put32(central, 0x81A4u << 16);
            Put32(central, (uint)offset);
            central.AddRange(entry.Name);
            central.AddRange(entry.Extra);
            central.AddRange(entry.Comment);
        }

        int directoryStart = bytes.Count;
        bytes.AddRange(central);
        byte[] comment = Encoding.UTF8.GetBytes(_comment);
        var end = new List<byte>();
        Put32(end, 0x06054B50);
        Put16(end, 0);
        Put16(end, 0);
        Put16(end, (ushort)_entries.Count);
        Put16(end, (ushort)_entries.Count);
        Put32(end, (uint)central.Count);
        Put32(end, (uint)directoryStart);
        Put16(end, (ushort)comment.Length);
        end.AddRange(comment);
        bytes.AddRange(end);
        File.WriteAllBytes(path, bytes.ToArray());
    }

    private static void Put16(List<byte> target, ushort value)
    {
        target.Add((byte)value);
        target.Add((byte)(value >> 8));
    }

    private static void Put64(List<byte> target, ulong value)
    {
        Put32(target, (uint)value);
        Put32(target, (uint)(value >> 32));
    }

    private static void Put32(List<byte> target, uint value)
    {
        Put16(target, (ushort)value);
        Put16(target, (ushort)(value >> 16));
    }
}

/// <summary>Saves a document on the calling thread, the way the tab does it with a worker: a snapshot, the run, and the adoption.</summary>
internal static class Saves
{
    public static void Now(ArchiveDocument document, Action<long, long>? progress = null, CancellationToken token = default)
    {
        using ArchiveSave save = document.BeginSave();
        using ArchiveSaveResult result = save.Run(progress, token);
        Assert.True(document.Adopt(result));
    }
}

/// <summary>What a document shows, for comparing trees: one line per entry, and the text of each file.</summary>
internal static class Trees
{
    /// <summary>One line per entry below the root: path, kind, size and the target of a link. Deleted entries are left out.</summary>
    public static string[] Lines(ArchiveListing listing) =>
        listing.Below(string.Empty)
            .Where(node => node.Change != ArchiveChange.Deleted)
            .Select(node => $"{node.Path} {node.Kind} {(node.Kind == ArchiveNodeKind.Folder ? "-" : node.Size?.ToString())} {node.LinkTarget ?? "-"}")
            .ToArray();

    /// <summary>The text of every file below the root, keyed by path.</summary>
    public static Dictionary<string, string> Texts(ArchiveListing listing)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ArchiveNode node in listing.Below(string.Empty).Where(node => node.Kind == ArchiveNodeKind.File && node.Change != ArchiveChange.Deleted))
        {
            using Stream content = listing.OpenContent(node.Path, default);
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            texts[node.Path] = Encoding.UTF8.GetString(copy.ToArray());
        }

        return texts;
    }
}

/// <summary>Runs an external tool that the test uses to check a saved file, when the tool is on the path.</summary>
internal static class ExternalTool
{
    /// <summary>Runs the tool with the arguments, and returns its exit code, or null when the tool is not installed.</summary>
    public static int? Run(string tool, params string[] arguments)
    {
        string? path = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator).Select(folder => Path.Combine(folder, tool)).FirstOrDefault(File.Exists);
        if (path is null)
        {
            return null;
        }

        var start = new System.Diagnostics.ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }
}
