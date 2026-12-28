namespace Termex.Tests;

/// <summary>A pipe is refused before an editor is chosen for it, and the preview does not read it.</summary>
public sealed class SpecialFileTabTests
{
    [Fact]
    public void OpeningAPipe_IsRefusedWithoutReadingIt()
    {
        if (!OperatingSystem.IsLinux()) return;
        FifoGuard? pipe = null;
        try
        {
            ArchiveTabTests.Run(root => pipe = new FifoGuard(Path.Combine(root, "pipe.json")), Steps);
        }
        finally
        {
            pipe?.Dispose();
        }

        IEnumerable<bool> Steps(ArchiveTabTests.Context c)
        {
            string path = Path.Combine(c.Root, "pipe.json");
            Assert.False(PreviewText.IsRegularFile(path));
            Assert.False(c.Workspace.Open(path));
            Assert.Equal("'pipe.json' is not a regular file, so it cannot be opened.", Assert.Single(c.Errors));
            Assert.False(pipe!.Fired);
            yield break;
        }
    }
}
