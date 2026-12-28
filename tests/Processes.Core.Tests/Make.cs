namespace Processes.Core.Tests;

/// <summary>Short forms of the model for tests.</summary>
internal static class Make
{
    public static ProcessInfo Info(int pid, int parent = 0, long? started = null, string name = "app", string[]? args = null, string? program = null,
        string? user = null, double cpu = 0, long memory = 0, long? disk = 0, string? service = null, int[]? ports = null, string system = "") => new()
    {
        Key = new ProcessKey(system, pid, started ?? pid),
        ParentPid = parent,
        Name = name,
        Arguments = args,
        Program = program,
        User = user,
        Cpu = TimeSpan.FromSeconds(cpu),
        Memory = memory,
        Disk = disk,
        Service = service,
        Ports = ports ?? [],
    };

    public static ProcessRow Row(int pid, int parent = 0, string? title = null, long? started = null, double cpu = 0, long memory = 0,
        double? disk = 0, bool ended = false, string[]? args = null, string name = "app", string system = "") =>
        new(Info(pid, parent, started, name, args, system: system, memory: memory), title ?? "p" + pid, cpu, disk, ended);

    public static ProcessSnapshot Snapshot(double at, params ProcessInfo[] processes) => new(TimeSpan.FromSeconds(at), processes, 2, 0, 0);
}
