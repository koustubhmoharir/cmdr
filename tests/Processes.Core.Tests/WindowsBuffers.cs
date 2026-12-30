using System.Buffers.Binary;
using System.Text;

namespace Processes.Core.Tests;

/// <summary>Builds what Windows would fill into buffers, as they would be at <see cref="Address"/>.</summary>
internal static class WindowsBuffers
{
    internal const ulong Address = 0x7000_0000_0000;

    internal static WindowsBuffer Buffer(byte[] bytes, int? length = null) => new(bytes, length ?? bytes.Length, Address);

    internal static void Put(byte[] bytes, int at, long value) => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), value);

    internal static void Put(byte[] bytes, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), value);

    internal static void Put(byte[] bytes, int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), value);

    /// <summary>Entries of 256 bytes and more, each with its name behind it, linked by their NextEntryOffset.</summary>
    internal static byte[] ProcessEntries(params (int Pid, int Parent, long Created, string? Name)[] processes)
    {
        var all = new MemoryStream();
        for (int i = 0; i < processes.Length; i++)
        {
            var (pid, parent, created, name) = processes[i];
            var text = Encoding.Unicode.GetBytes(name ?? "");
            var entry = new byte[256 + (text.Length + 8) / 8 * 8];
            Put(entry, 0, i == processes.Length - 1 ? 0 : entry.Length);
            Put(entry, 0x20, created);
            Put(entry, 0x50, (long)pid);
            Put(entry, 0x58, (long)parent);
            if (name is not null)
            {
                Put(entry, 0x38, (ushort)text.Length);
                Put(entry, 0x40, (long)(Address + (ulong)all.Length + 256));
                text.CopyTo(entry, 256);
            }

            all.Write(entry);
        }

        return all.ToArray();
    }

    internal static (byte[] Bytes, int Count) Services(params (int Pid, string Name)[] services)
    {
        var names = new MemoryStream();
        var bytes = new byte[services.Length * 56];
        for (int i = 0; i < services.Length; i++)
        {
            Put(bytes, i * 56, (long)(Address + (ulong)(bytes.Length + names.Length)));
            Put(bytes, i * 56 + 44, services[i].Pid);
            names.Write(Encoding.Unicode.GetBytes(services[i].Name + "\0"));
        }

        return ([.. bytes, .. names.ToArray()], services.Length);
    }

    internal static byte[] Listeners(bool v6, params (int Port, int Pid)[] rows)
    {
        int size = v6 ? 56 : 24;
        var table = new byte[4 + rows.Length * size];
        Put(table, 0, rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            int at = 4 + i * size;
            BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(at + (v6 ? 20 : 8)), (ushort)rows[i].Port);
            Put(table, at + (v6 ? 52 : 20), rows[i].Pid);
        }

        return table;
    }
}
