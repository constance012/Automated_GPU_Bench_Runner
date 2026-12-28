namespace GpuBenchRunner.Core.Config;

/// <summary>
/// How long FurMark and OCCT run: whole minutes picked on the form, kept as the step's <c>durationSeconds</c>.
/// </summary>
public static class RunTimer
{
    public const int DefaultMinutes = 10;
    public const int MinMinutes = 1;

    /// <summary>Only what the form's box accepts; long enough for any run.</summary>
    public const int MaxMinutes = 999;

    /// <summary>The step's run time; <see cref="DefaultMinutes"/> when <c>durationSeconds</c> is 0.</summary>
    public static TimeSpan Of(StepConfig step) =>
        step.DurationSeconds > 0 ? TimeSpan.FromSeconds(step.DurationSeconds) : TimeSpan.FromMinutes(DefaultMinutes);

    /// <summary>The step's run time as the form shows it: whole minutes, a part of a minute counting as one.</summary>
    public static int Minutes(StepConfig step) =>
        (int)Math.Clamp(Math.Ceiling(Of(step).TotalMinutes), MinMinutes, MaxMinutes);

    public static void SetMinutes(StepConfig step, int minutes) =>
        step.DurationSeconds = Math.Clamp(minutes, MinMinutes, MaxMinutes) * 60;
}
