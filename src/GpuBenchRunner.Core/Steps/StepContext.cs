using System.Collections.Concurrent;
using System.Diagnostics;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Steps;

/// <summary>Everything a step needs for one run.</summary>
public sealed class StepContext(CardInfo card, StepConfig config, IProgress<string>? log = null)
{
    private readonly ConcurrentBag<Process> _processes = [];

    public CardInfo Card { get; } = card;

    public StepConfig Config { get; } = config;

    /// <summary>Full path of the PNG this step saves, built from the step's template and folder.</summary>
    public string OutputPath { get; } = config.BuildOutputPath(card);

    public IProgress<string>? Log { get; } = log;

    public IReadOnlyCollection<Process> Processes => _processes;

    public void Info(string message) => Log?.Report($"[{Config.Id}] {message}");

    /// <summary>Remember a child process so Cancel / Close can kill it.</summary>
    public Process TrackProcess(Process process)
    {
        _processes.Add(process);
        return process;
    }

    /// <summary>Kills every tracked process tree that is still running. Never throws.</summary>
    public void KillTrackedProcesses()
    {
        foreach (var process in _processes)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already gone.
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Info($"Could not kill PID {process.Id}: {ex.Message}");
            }
        }
    }
}
