using System.Buffers;
using System.Buffers.Binary;

namespace Processes.Core;

/// <summary>What was read of a process beyond what the list could read. A null value was not to be had.</summary>
/// <param name="User">The name of the user, as the list shows it.</param>
/// <param name="Folder">The working folder, which only the details show.</param>
public sealed record LearnedProcess(ProcessKey Key, string? CommandLine, string? User, string? Program, string? Folder)
{
    /// <summary>The process with what it lacks taken from this. What it has is never replaced.</summary>
    public ProcessInfo Fill(ProcessInfo info) => info with
    {
        CommandLine = info.CommandLine ?? CommandLine,
        Arguments = info.Arguments ?? (info.CommandLine is null && CommandLine is { } line ? WindowsParsers.Arguments(line) : null),
        User = info.User ?? User,
        Program = info.Program ?? Program,
    };
}

/// <summary>
/// The answer of the administrator process: a header of "TXPA", the version, the kind and the length of the rest, then the number of
/// entries and the entries. Numbers are little endian, and a text is its number of characters, -1 for none, and its UTF-16 code units.
/// What is read is not trusted: anything unexpected is an <see cref="InvalidDataException"/>, and what was not asked for is dropped.
/// </summary>
public static class ElevatedFormat
{
    public const int HeaderLength = 10;

    /// <summary>The most processes one request can name.</summary>
    public const int MaxKeys = 2000;

    internal const int MaxLength = 64 * 1024 * 1024, MaxText = 32767, MaxReadings = 100_000;

    private const byte Version = 1, Ends = 1, Readings = 2;

    private static ReadOnlySpan<byte> Magic => "TXPA"u8;

    public static byte[] Write(IReadOnlyList<EndResult> results) => Write(Ends, results, static (writer, result) =>
    {
        Key(writer, result.Key);
        writer.Write((byte)result.Outcome);
        Text(writer, result.Message);
    });

    public static byte[] Write(IReadOnlyList<LearnedProcess> processes) => Write(Readings, processes, static (writer, process) =>
    {
        Key(writer, process.Key);
        Text(writer, process.CommandLine);
        Text(writer, process.User);
        Text(writer, process.Program);
        Text(writer, process.Folder);
    });

    /// <summary>The length of what follows the header.</summary>
    public static int BodyLength(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderLength || !header[..4].SequenceEqual(Magic))
            throw Invalid("It is not an answer of termex.");
        if (header[4] != Version)
            throw Invalid("It has another version.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(header[6..]);
        return length is >= 4 and <= MaxLength - HeaderLength ? length : throw Invalid("Its length is wrong.");
    }

    /// <summary>The results in the order of the keys. A process without an answer has failed.</summary>
    public static IReadOnlyList<EndResult> ReadEnds(byte[] answer, IReadOnlyList<ProcessKey> asked)
    {
        var reader = Open(answer, Ends, MaxKeys, out int count);
        var results = new Dictionary<ProcessKey, EndResult>();
        for (int i = 0; i < count; i++)
        {
            var key = reader.Key();
            byte outcome = reader.Byte();
            if (!Enum.IsDefined((EndOutcome)outcome))
                throw Invalid("It has an unknown outcome.");
            results.TryAdd(key, new(key, (EndOutcome)outcome, reader.Text() ?? ""));
        }

        reader.End();
        return [.. asked.Select(key => results.GetValueOrDefault(key) ?? new EndResult(key, EndOutcome.Failed, "There was no answer for this process."))];
    }

    /// <summary>What was read of those that were asked for.</summary>
    public static IReadOnlyList<LearnedProcess> ReadProcesses(byte[] answer, IReadOnlyCollection<ProcessKey> asked)
    {
        var reader = Open(answer, Readings, MaxReadings, out int count);
        var wanted = asked.ToHashSet();
        var processes = new List<LearnedProcess>();
        for (int i = 0; i < count; i++)
        {
            var process = new LearnedProcess(reader.Key(), reader.Text(), reader.Text(), reader.Text(), reader.Text());
            // Once each.
            if (wanted.Remove(process.Key))
                processes.Add(process);
        }

        reader.End();
        return processes;
    }

    private static Exception Invalid(string why) => new InvalidDataException($"The answer of the administrator process cannot be read. {why}");

    // Entries that would make the answer too long are left out.
    private static byte[] Write<T>(byte kind, IReadOnlyList<T> entries, Action<BinaryWriter, T> write)
    {
        var all = new MemoryStream();
        var writer = new BinaryWriter(all);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(kind);
        writer.Write(0);
        writer.Write(0);
        int count = 0;
        foreach (var entry in entries)
        {
            long before = all.Length;
            write(writer, entry);
            if (all.Length > MaxLength)
            {
                all.SetLength(before);
                break;
            }

            count++;
        }

        var bytes = all.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(6), bytes.Length - HeaderLength);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HeaderLength), count);
        return bytes;
    }

    private static void Key(BinaryWriter writer, ProcessKey key)
    {
        writer.Write(key.Pid);
        writer.Write(key.Started);
    }

    // Code unit by code unit, so that an unpaired surrogate stays as it was.
    private static void Text(BinaryWriter writer, string? text)
    {
        if (text is null || text.Length > MaxText)
        {
            writer.Write(-1);
            return;
        }

        writer.Write(text.Length);
        foreach (char c in text)
            writer.Write((ushort)c);
    }

    private static Reader Open(byte[] answer, byte kind, int most, out int count)
    {
        int length = BodyLength(answer);
        if (answer.Length != HeaderLength + length)
            throw Invalid("Its length is wrong.");
        if (answer[5] != kind)
            throw Invalid("It answers something else.");
        var reader = new Reader(answer);
        count = reader.Int();
        return count >= 0 && count <= most ? reader : throw Invalid("It has too many entries.");
    }

    private sealed class Reader(byte[] answer)
    {
        private int _at = HeaderLength;

        private ReadOnlySpan<byte> Take(int length)
        {
            if (length > answer.Length - _at)
                throw Invalid("It is cut off.");
            var taken = answer.AsSpan(_at, length);
            _at += length;
            return taken;
        }

        public byte Byte() => Take(1)[0];

        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        public ProcessKey Key() => new("", Int(), BinaryPrimitives.ReadInt64LittleEndian(Take(8)));

        public string? Text()
        {
            int length = Int();
            if (length == -1)
                return null;
            if (length is < 0 or > MaxText)
                throw Invalid("A text is too long.");
            var bytes = Take(length * 2);
            var text = new char[length];
            for (int i = 0; i < length; i++)
                text[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(bytes[(i * 2)..]);
            return new string(text);
        }

        public void End()
        {
            if (_at != answer.Length)
                throw Invalid("It goes on after its end.");
        }
    }
}
