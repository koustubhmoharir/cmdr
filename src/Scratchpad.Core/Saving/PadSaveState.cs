namespace Scratchpad.Core.Saving;

/// <summary>Where the automatic saving of a scratchpad stands.</summary>
public enum PadSaveState
{
    /// <summary>The file holds the newest state.</summary>
    Saved,

    /// <summary>The newest state is being written, or waits for the write before it.</summary>
    Saving,

    /// <summary>A write failed. It is tried again at the next change and at intervals.</summary>
    Failed,

    /// <summary>The file was changed from outside, and nothing is written until the user has decided.</summary>
    Paused,
}

/// <summary>Why saving is paused.</summary>
public enum PadPause
{
    /// <summary>Saving is not paused.</summary>
    None,

    /// <summary>The file was changed while changes waited to be written; it is a scratchpad.</summary>
    Changed,

    /// <summary>The file was deleted or moved.</summary>
    Deleted,

    /// <summary>The file was changed and is no scratchpad now.</summary>
    NotAScratchpad,
}
