namespace Shared.Core;

/// <summary>
/// The CRC-32 that zip uses (the IEEE polynomial, reflected), table-driven. Used to check each entry while it is read.
/// </summary>
internal static class ArchiveCrc32
{
    /// <summary>The value before the first byte.</summary>
    internal const uint Initial = 0xFFFFFFFF;

    private const uint Polynomial = 0xEDB88320;

    private static readonly uint[] Table = BuildTable();

    /// <summary>Adds bytes to a running value that started at <see cref="Initial"/>.</summary>
    internal static uint Update(uint running, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            running = Table[(running ^ b) & 0xFF] ^ (running >> 8);
        }

        return running;
    }

    /// <summary>The CRC-32 of everything added so far.</summary>
    internal static uint Finish(uint running) => ~running;

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? Polynomial ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
