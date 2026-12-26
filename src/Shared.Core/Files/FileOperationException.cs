namespace Shared.Core;

/// <summary>
/// A file operation on a file or folder failed in an expected way: the name is not usable, the item is missing or already exists,
/// or the file system refused. The message is meant for the user and names the item.
/// </summary>
public sealed class FileOperationException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message for the user.</param>
    public FileOperationException(string message) : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">The message for the user.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public FileOperationException(string message, Exception innerException) : base(message, innerException)
    {
    }

    /// <summary>Whether a rename failed because the requested name already exists.</summary>
    public bool IsRenameCollision { get; init; }

    /// <summary>The path of the item the operation concerned.</summary>
    public required string Path { get; init; }
}
