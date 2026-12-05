namespace Dbx.Core.Execution;

/// <summary>What a message in the messages tab reports.</summary>
public enum MessageKind
{
    /// <summary>A server message, such as the output of PRINT or RAISE NOTICE, or a note such as "Cancelled.".</summary>
    Info,

    /// <summary>The rows a statement affected.</summary>
    RowsAffected,

    /// <summary>An error that ended the run or a template problem.</summary>
    Error,
}

/// <summary>A message for the messages tab.</summary>
/// <param name="Kind">What the message reports.</param>
/// <param name="Text">The text to show.</param>
/// <param name="Line">The line of the editor the message refers to (one-based, as the editor numbers lines), or null.</param>
public sealed record ExecutionMessage(MessageKind Kind, string Text, int? Line);
