using System.Globalization;
using Cmdr.Core.Processes;

namespace Cmdr.Core.Session;

/// <summary>Kind of status shown for a command. The UI maps each kind to a color.</summary>
public enum StatusKind
{
    /// <summary>Never started.</summary>
    Idle,

    /// <summary>Waiting in a sequence.</summary>
    Queued,

    /// <summary>Leader is running.</summary>
    Running,

    /// <summary>A graceful stop was requested.</summary>
    Stopping,

    /// <summary>Exited with code 0.</summary>
    Success,

    /// <summary>Exited with a non-zero code, or failed to start.</summary>
    Failure,

    /// <summary>Exited, but processes from the run are still alive.</summary>
    Warning,

    /// <summary>Exited after a graceful stop or a force kill was requested. The exit code does not decide success.</summary>
    Stopped,

    /// <summary>Running, and the command's ready pattern has not matched yet (or a busy pattern matched last).</summary>
    Starting,

    /// <summary>Running, and the command's ready pattern matched last.</summary>
    Ready,
}

/// <summary>The text shown for a command in the list.</summary>
/// <param name="Glyph">Single status glyph.</param>
/// <param name="Kind">Status kind, for coloring.</param>
/// <param name="Started">Local start time as <c>HH:mm:ss</c>, or an em dash.</param>
/// <param name="Detail">Elapsed time, stop or exit information.</param>
public readonly record struct StatusText(string Glyph, StatusKind Kind, string Started, string Detail);

/// <summary>The kind of a part of <see cref="StatusText.Detail"/>, for coloring.</summary>
public enum DetailPartKind
{
    /// <summary>A state word, such as <c>starting</c>, <c>ready</c>, <c>stopped</c> or <c>exit 1</c>.</summary>
    State,

    /// <summary>An elapsed time, such as <c>0:07</c>.</summary>
    Duration,

    /// <summary>A count, such as <c>2 left</c>.</summary>
    Count,
}

/// <summary>A part of <see cref="StatusText.Detail"/>.</summary>
/// <param name="Text">The text of the part.</param>
/// <param name="Kind">The kind of the part, for coloring.</param>
/// <param name="Before">The text drawn before the part: <c>" · "</c> between parts that are separated by it, a space, or empty for the first part.</param>
public readonly record struct DetailPart(string Text, DetailPartKind Kind, string Before = "");

/// <summary>Turns process snapshots into the status text of the command list.</summary>
public static class StatusFormatter
{
    private const string NoValue = "—";

    private const string Dot = " · ";

    /// <summary>
    /// Formats the status of a command. A running or stopping process is shown as such even if it is queued;
    /// otherwise a queued command shows as queued. The detail is the concatenation of <see cref="DetailParts"/>.
    /// </summary>
    /// <param name="snapshot">The process snapshot.</param>
    /// <param name="queued">Whether the command waits in a sequence.</param>
    /// <param name="now">The current time, used for elapsed durations.</param>
    public static StatusText Format(ProcessSnapshot snapshot, bool queued, DateTimeOffset now)
    {
        Shape shape = Describe(snapshot, queued, now);
        return new StatusText(shape.Glyph, shape.Kind, shape.Started, Join(shape.Parts));
    }

    /// <summary>
    /// The parts of the detail that <see cref="Format"/> shows for the same inputs, in order. Joining each part's
    /// <see cref="DetailPart.Before"/> and <see cref="DetailPart.Text"/> gives <see cref="StatusText.Detail"/>.
    /// </summary>
    /// <param name="snapshot">The process snapshot.</param>
    /// <param name="queued">Whether the command waits in a sequence.</param>
    /// <param name="now">The current time, used for elapsed durations.</param>
    public static IReadOnlyList<DetailPart> DetailParts(ProcessSnapshot snapshot, bool queued, DateTimeOffset now) =>
        Describe(snapshot, queued, now).Parts;

    /// <summary>
    /// Formats a duration: negative values become zero; under an hour <c>m:ss</c>; under a day <c>h:mm:ss</c>;
    /// otherwise <c>{days}d hh:mm:ss</c>.
    /// </summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span.TotalDays >= 1)
        {
            return FormattableString.Invariant($"{span.Days}d {span.Hours:00}:{span.Minutes:00}:{span.Seconds:00}");
        }

        if (span.TotalHours >= 1)
        {
            return FormattableString.Invariant($"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}");
        }

        return FormattableString.Invariant($"{span.Minutes}:{span.Seconds:00}");
    }

    /// <summary>Everything <see cref="Format"/> and <see cref="DetailParts"/> show for one status.</summary>
    private readonly record struct Shape(string Glyph, StatusKind Kind, string Started, IReadOnlyList<DetailPart> Parts);

    private static Shape Describe(ProcessSnapshot snapshot, bool queued, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string started = snapshot.StartedAt is { } startedAt
            ? startedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : NoValue;

        switch (snapshot.State)
        {
            case ProcessState.Running:
                return snapshot.Readiness switch
                {
                    ProcessReadiness.Starting => new Shape(
                        "⧗",
                        StatusKind.Starting,
                        started,
                        new[]
                        {
                            new DetailPart("starting", DetailPartKind.State),
                            new DetailPart(Duration(Between(snapshot.ReadinessSince, now)), DetailPartKind.Duration, " "),
                        }),
                    ProcessReadiness.Ready => new Shape(
                        "●",
                        StatusKind.Ready,
                        started,
                        new[]
                        {
                            new DetailPart("ready", DetailPartKind.State),
                            new DetailPart(Duration(Between(snapshot.StartedAt, now)), DetailPartKind.Duration, Dot),
                        }),
                    _ => new Shape(
                        "⧗",
                        StatusKind.Running,
                        started,
                        new[] { new DetailPart(Duration(Between(snapshot.StartedAt, now)), DetailPartKind.Duration) }),
                };

            case ProcessState.Stopping:
                return new Shape(
                    "◌",
                    StatusKind.Stopping,
                    started,
                    new[]
                    {
                        new DetailPart("stopping", DetailPartKind.State),
                        new DetailPart(Duration(Between(snapshot.StopRequestedAt, now)), DetailPartKind.Duration, " "),
                    });
        }

        if (queued)
        {
            return new Shape("…", StatusKind.Queued, NoValue, new[] { new DetailPart("queued", DetailPartKind.State) });
        }

        switch (snapshot.State)
        {
            case ProcessState.NotStarted:
                return new Shape("·", StatusKind.Idle, NoValue, Array.Empty<DetailPart>());

            case ProcessState.FailedToStart:
                return new Shape("✗", StatusKind.Failure, NoValue, new[] { new DetailPart("failed to start", DetailPartKind.State) });

            case ProcessState.Exited when snapshot.HasLeftovers:
                return new Shape(
                    "⚠",
                    StatusKind.Warning,
                    started,
                    new[]
                    {
                        new DetailPart($"exit {ExitCodeText(snapshot)}", DetailPartKind.State),
                        new DetailPart(
                            $"{(snapshot.LeftoverCountUnknown ? "?" : snapshot.LeftoverCount.ToString(CultureInfo.InvariantCulture))} left",
                            DetailPartKind.Count,
                            Dot),
                    });

            case ProcessState.Exited when snapshot.StopRequested:
                return new Shape(
                    "∎",
                    StatusKind.Stopped,
                    started,
                    new[]
                    {
                        new DetailPart("stopped", DetailPartKind.State),
                        new DetailPart($"exit {ExitCodeText(snapshot)}", DetailPartKind.State, Dot),
                        new DetailPart(Duration(Span(snapshot.StartedAt, snapshot.ExitedAt)), DetailPartKind.Duration, Dot),
                    });

            case ProcessState.Exited:
                return new Shape(
                    snapshot.ExitCode == 0 ? "✓" : "✗",
                    snapshot.ExitCode == 0 ? StatusKind.Success : StatusKind.Failure,
                    started,
                    new[]
                    {
                        new DetailPart($"exit {ExitCodeText(snapshot)}", DetailPartKind.State),
                        new DetailPart(Duration(Span(snapshot.StartedAt, snapshot.ExitedAt)), DetailPartKind.Duration, Dot),
                    });

            default:
                throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.State, "Unknown process state.");
        }
    }

    private static string Join(IEnumerable<DetailPart> parts) => string.Concat(parts.Select(part => part.Before + part.Text));

    private static TimeSpan Between(DateTimeOffset? start, DateTimeOffset now) =>
        start is { } s ? now - s : TimeSpan.Zero;

    private static TimeSpan Span(DateTimeOffset? start, DateTimeOffset? end) =>
        start is { } s && end is { } e ? e - s : TimeSpan.Zero;

    private static string ExitCodeText(ProcessSnapshot snapshot) =>
        snapshot.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "?";
}
