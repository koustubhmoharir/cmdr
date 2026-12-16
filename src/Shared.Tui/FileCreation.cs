namespace Shared.Tui;

/// <summary>
/// What an editor does with a path that has no file. The host decides it: a path the user opened is expected to exist, and a new file the
/// user named has already been confirmed, so only a path that was not asked for as a new file asks the question.
/// </summary>
public enum FileCreation
{
    /// <summary>The file is expected to exist. A missing file is an error.</summary>
    None,

    /// <summary>A missing file is created after the editor asks whether to create it.</summary>
    Ask,

    /// <summary>A missing file is created without a question, because the user already asked for a new file of that name.</summary>
    Confirmed,
}
