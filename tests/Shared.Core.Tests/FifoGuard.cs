using System.Diagnostics;

namespace Shared.Core.Tests;

/// <summary>
/// A named pipe whose readers are released after a time limit, so that code which opens it fails its test and does not hang it.
/// Linux only.
/// </summary>
internal sealed class FifoGuard : IDisposable
{
    private readonly Timer _timer;

    public FifoGuard(string path)
    {
        using (Process process = Process.Start("mkfifo", [path]))
        {
            Assert.True(process.WaitForExit(10_000));
            Assert.Equal(0, process.ExitCode);
        }

        // Opening a pipe for both ways never blocks, and closing it ends the read of whoever waits.
        _timer = new Timer(_ =>
        {
            Fired = true;
            new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite).Dispose();
        }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
    }

    /// <summary>Whether the time limit was reached.</summary>
    public bool Fired { get; private set; }

    public void Dispose()
    {
        using var done = new ManualResetEvent(false);
        if (_timer.Dispose(done)) done.WaitOne();
    }
}
