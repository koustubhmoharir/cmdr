using Shared.Core;

namespace Termex.Tests;

/// <summary>
/// A home trash for one test, in a new folder of its own, so that nothing a test moves to the Trash reaches the real one. Disposing it resets the hook
/// and removes the folder.
/// </summary>
internal sealed class TestHomeTrash : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"termex-home-trash-{Guid.NewGuid():N}");

    public TestHomeTrash()
    {
        Folder = Path.Combine(_parent, "Trash");
        TrashBin.HomeTrashOverride.Value = Folder;
    }

    /// <summary>The home trash of the test. The Trash makes its folders when they are needed.</summary>
    public string Folder { get; }

    public void Dispose()
    {
        TrashBin.HomeTrashOverride.Value = null;
        if (Directory.Exists(_parent)) Directory.Delete(_parent, true);
    }
}

/// <summary>The choices of the delete confirmation, by their labels, so that a test that means a permanent delete does not depend on the order.</summary>
internal static class DeleteChoice
{
    /// <summary>The index of the permanent delete among the choices the confirmation offers.</summary>
    public static int Permanently(string[] choices) => Array.IndexOf(choices, "Delete _permanently");
}
