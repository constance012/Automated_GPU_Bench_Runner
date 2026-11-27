namespace GpuBenchRunner.Core.Steps;

/// <summary>
/// One benchmark in the job. The runner calls the stages in order:
/// Launch → WaitReady → Start → WaitDone → Capture → Close.
/// <see cref="CloseAsync"/> is always called (also after a failure or cancel) and must not throw for an
/// already-exited process.
/// </summary>
public interface IBenchmarkStep
{
    /// <summary>Matches <see cref="Config.StepConfig.Id"/>.</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>Start the process(es). Register them with <see cref="StepContext.TrackProcess"/> so Cancel can kill them.</summary>
    Task LaunchAsync(StepContext context, CancellationToken cancellationToken);

    /// <summary>Wait until the app's window is up and usable.</summary>
    Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken);

    /// <summary>Kick off the test (button click, hotkey, or nothing if the command line already starts it).</summary>
    Task StartAsync(StepContext context, CancellationToken cancellationToken);

    /// <summary>Wait for the run to finish (own timer, pixel check, or window change).</summary>
    Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken);

    /// <summary>Screenshot the result window to <see cref="StepContext.OutputPath"/> and return the saved path.</summary>
    Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken);

    /// <summary>Close or kill everything the step started.</summary>
    Task CloseAsync(StepContext context, CancellationToken cancellationToken);
}

/// <summary>A step that tidies up once its screenshot has reached the synced folder (the Game step removes the source).</summary>
public interface ISavedStep
{
    /// <summary>Called after the PNG was moved to <see cref="StepContext.FinalPath"/>; must not throw.</summary>
    void OnSaved(StepContext context);
}
