namespace Csvedit.Core.Document;

/// <summary>
/// An edit the document refuses. The message is for the user; nothing was changed by the refused operation.
/// </summary>
public sealed class CsvEditException : Exception
{
    /// <summary>Creates the exception with the message shown to the user.</summary>
    public CsvEditException(string message) : base(message)
    {
    }
}
