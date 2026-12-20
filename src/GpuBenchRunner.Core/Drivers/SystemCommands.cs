using System.Diagnostics;
using System.Text;

namespace GpuBenchRunner.Core.Drivers;

/// <summary>The result of a command the Driver tab ran (bcdedit, schtasks, pnputil, an installer).</summary>
public sealed record CommandResult(int ExitCode, string Output)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>Runs Windows' own tools and installers, hidden, and waits for them.</summary>
public static class SystemCommands
{
    /// <summary>Runs <paramref name="exe"/> with arguments passed one by one (quoted as needed) and returns its exit code and output.</summary>
    public static async Task<CommandResult> RunAsync(
        string exe,
        IEnumerable<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null,
        bool captureOutput = true)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = captureOutput,
            RedirectStandardError = captureOutput,
            WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(exe) ?? string.Empty,
        };
        if (captureOutput)
        {
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;
        }

        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        foreach (var (key, value) in environment ?? new Dictionary<string, string>())
            info.Environment[key] = value;

        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {exe}.");
        var output = new StringBuilder();
        if (captureOutput)
        {
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(exe)} did not finish within {timeout.TotalMinutes:0} minutes.");
        }

        lock (output)
            return new CommandResult(process.ExitCode, output.ToString().Trim());
    }

    /// <summary>A tool in System32 (bcdedit, schtasks, pnputil, shutdown), the 64-bit one.</summary>
    public static string System32(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);
}
