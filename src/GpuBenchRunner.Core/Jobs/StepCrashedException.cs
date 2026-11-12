namespace GpuBenchRunner.Core.Jobs;

/// <summary>
/// The tool under test crashed: its process exited early, its window stopped responding for too long, or Windows
/// showed a "has stopped working" dialog for it. Aborts the whole job.
/// </summary>
public sealed class StepCrashedException(string message) : Exception(message);
