namespace GpuBenchRunner.Core.Jobs;

/// <summary>Colour of a console line.</summary>
public enum ConsoleLevel
{
    Info,
    Success,
    Warning,
    Error,
}

public enum StepState
{
    Pending,
    Running,
    Passed,
    Failed,
    Skipped,

    /// <summary>Finished and saved its screenshot, but a check failed (OCCT VRAM errors): failed for the card.</summary>
    FailedCheck,
}

/// <summary>Something the UI shows while a job runs. Reported through <see cref="IProgress{T}"/>.</summary>
public abstract record JobEvent;

/// <summary>One line for the console. <paramref name="Source"/> is a step id, or "job" / "watchdog" / "app".</summary>
public sealed record ConsoleEvent(DateTime Time, ConsoleLevel Level, string Source, string Message) : JobEvent;

/// <summary>Time left in a timed wait (e.g. FurMark's 10 minutes).</summary>
public sealed record TimerEvent(string StepId, TimeSpan Remaining, TimeSpan Total) : JobEvent;

public sealed record StepStateEvent(string StepId, StepState State) : JobEvent;

/// <summary>The Game step's game has opened its window: time for the operator to run its benchmark (a chime plays).</summary>
public sealed record GameReadyEvent(string StepId, string Game) : JobEvent;
