namespace Shared.Core;

/// <summary>
/// The user's answer to a <see cref="FileConflict"/>. When <see cref="ForAll"/> is true, the choice is used for every later conflict of the
/// job without asking, except that an <see cref="ConflictChoice.Overwrite"/> is still asked about where the target cannot be overwritten.
/// </summary>
public sealed record ConflictAnswer(ConflictChoice Choice, bool ForAll);
