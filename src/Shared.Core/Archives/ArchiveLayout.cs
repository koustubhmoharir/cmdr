namespace Shared.Core;

/// <summary>Where the entries of an archive go when it is extracted.</summary>
public enum ArchiveLayout
{
    /// <summary>The archive's own structure: a top-level folder stays a folder in the target.</summary>
    AsIs,

    /// <summary>
    /// What is in the single top-level folder lands directly in the target. Without a top-level folder it is the same as <see cref="AsIs"/>.
    /// </summary>
    Contents,

    /// <summary>
    /// The entries go into a new folder with the given name. A single top-level folder is replaced by that folder, so that its contents
    /// land in the new one.
    /// </summary>
    NewFolder,
}
