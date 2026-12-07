namespace Csvedit.Core.Document;

/// <summary>
/// The file changed on disk since the document read it (its stat differs from the one taken at open or at the last save), so the
/// document cannot take a snapshot of the bytes it was built from. Nothing was changed: the app reloads the file.
/// </summary>
public sealed class FileChangedException : Exception
{
    /// <summary>Creates the exception for the file at path.</summary>
    public FileChangedException(string path) : base($"The file '{path}' changed on disk.")
    {
        Path = path;
    }

    /// <summary>The full path of the file.</summary>
    public string Path { get; }
}
