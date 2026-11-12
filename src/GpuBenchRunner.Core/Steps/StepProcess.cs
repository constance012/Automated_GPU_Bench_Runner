using System.Diagnostics;

namespace GpuBenchRunner.Core.Steps;

/// <summary>Shared process handling for steps.</summary>
public static class StepProcess
{
    /// <summary>
    /// Starts the step's <c>exePath</c> with its <c>args</c> (plus <paramref name="extraArgs"/> from form options)
    /// and tracks it as the main process.
    /// </summary>
    public static Process Start(StepContext context, string? extraArgs = null)
    {
        var config = context.Config;
        if (!File.Exists(config.ExePath))
            throw new FileNotFoundException($"{config.DisplayName} not found at '{config.ExePath}'.", config.ExePath);

        var args = string.Join(' ', new[] { config.Args, extraArgs }.Where(a => !string.IsNullOrWhiteSpace(a)));
        var process = Process.Start(new ProcessStartInfo(config.ExePath, args)
        {
            WorkingDirectory = Path.GetDirectoryName(config.ExePath) ?? string.Empty,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException($"Could not start {config.ExePath}.");

        context.TrackProcess(process, isMain: true);
        context.Info($"Started {Path.GetFileName(config.ExePath)} {args} (PID {process.Id}).".Replace("  ", " "));
        return process;
    }

    /// <summary>Asks the main window to close, then waits; the runner kills whatever is left afterwards.</summary>
    public static async Task CloseGracefullyAsync(StepContext context, TimeSpan wait, CancellationToken cancellationToken)
    {
        if (context.MainProcess is not { } process)
            return;

        try
        {
            if (process.HasExited)
                return;
            process.CloseMainWindow();
            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            waitCts.CancelAfter(wait);
            await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Did not close in time; KillTrackedProcesses handles it.
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
