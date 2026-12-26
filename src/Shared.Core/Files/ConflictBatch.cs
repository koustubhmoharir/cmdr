namespace Shared.Core;

/// <summary>An action for one reviewed name conflict.</summary>
public enum ConflictAction
{
    /// <summary>Leave the source alone.</summary>
    Skip,
    /// <summary>Replace the existing file or link.</summary>
    Overwrite,
    /// <summary>Combine two folders.</summary>
    Merge,
    /// <summary>Move the existing entry to the supplied name.</summary>
    RenameExisting,
    /// <summary>Place the source under the supplied name.</summary>
    RenameNew,
}

/// <summary>A decision and, for a rename, the complete new leaf name. OverwriteChildren applies to a merged tree.</summary>
public sealed record ConflictDecision(ConflictAction Action, string? Name = null, bool OverwriteChildren = false);

/// <summary>A set of conflicts awaiting review. ReservedTargets contains immediate destination paths reserved by the sources.</summary>
public sealed record ConflictBatch(FileJobKind Kind, string Destination, IReadOnlyList<FileConflict> Items, int SourceCount, bool IsPending, IReadOnlyList<string> ReservedTargets, int Completed = 0, int ErrorCount = 0, bool IsRename = false);

/// <summary>Decisions keyed by absolute source path. A partial set leaves the other items pending.</summary>
public sealed record ConflictResolution(IReadOnlyDictionary<string, ConflictDecision> Decisions, bool Cancel = false);
