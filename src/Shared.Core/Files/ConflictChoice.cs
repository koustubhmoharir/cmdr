namespace Shared.Core;

/// <summary>What to do with a source whose target name is taken.</summary>
public enum ConflictChoice
{
    /// <summary>Leaves the source where it is. Nothing at the target is changed.</summary>
    Skip,

    /// <summary>Replaces the target. Allowed only where <see cref="FileConflict.CanOverwrite"/> is true.</summary>
    Overwrite,

    /// <summary>Puts the source under a free name beside the target, such as "name (2).ext".</summary>
    KeepBoth,

    /// <summary>Stops the job. The items already done stay done.</summary>
    Cancel,
}
