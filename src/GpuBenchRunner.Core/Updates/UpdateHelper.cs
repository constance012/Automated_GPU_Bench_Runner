using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace GpuBenchRunner.Core.Updates;

public enum UpdateKind
{
    /// <summary>The unpacked download replaces this build, which becomes the previous one.</summary>
    Update,

    /// <summary>The previous build comes back; the build left isn't kept (GitHub offers it again).</summary>
    RollBack,
}

/// <summary>What the helper does once the runner (<paramref name="ProcessId"/>) has closed; passed to it as a file.</summary>
public sealed record UpdatePlan(UpdateKind Kind, string Folder, int ProcessId, string From, string To)
{
    /// <summary>The argument the helper is started with, followed by the plan's path.</summary>
    public const string Argument = "--apply-update";

    private static string PathIn(RunnerFolder folder) => Path.Combine(folder.Update, "plan.json");

    /// <summary>Writes the plan and starts the helper; the runner must close right after.</summary>
    public void Start()
    {
        var folder = new RunnerFolder(Folder);
        folder.CopyHelper();
        File.WriteAllText(PathIn(folder), JsonSerializer.Serialize(this));
        // Started directly by the elevated runner, so it is elevated too, without a UAC prompt.
        var start = new ProcessStartInfo(folder.HelperExe) { UseShellExecute = false, WorkingDirectory = folder.Update };
        start.ArgumentList.Add(Argument);
        start.ArgumentList.Add(PathIn(folder));
        using var process = Process.Start(start) ?? throw new UpdateException("The update helper did not start.");
    }

    public static UpdatePlan? Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>How an update ended, left by the helper for the runner it started to show in its console.</summary>
public sealed record UpdateResult(bool Succeeded, string Message)
{
    private static string PathIn(RunnerFolder folder) => Path.Combine(folder.Update, "result.json");

    public void Save(RunnerFolder folder)
    {
        Directory.CreateDirectory(folder.Update);
        // Written next to it first, so the runner never reads half a file.
        var part = PathIn(folder) + ".part";
        File.WriteAllText(part, JsonSerializer.Serialize(this));
        File.Move(part, PathIn(folder), overwrite: true);
    }

    /// <summary>Null until the helper has finished.</summary>
    public static UpdateResult? Load(RunnerFolder folder)
    {
        try
        {
            return File.Exists(PathIn(folder)) ? JsonSerializer.Deserialize<UpdateResult>(File.ReadAllText(PathIn(folder))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>The runner's process, as the helper sees it.</summary>
public interface IRunnerHost
{
    /// <summary>False when it is still running after <paramref name="timeout"/>.</summary>
    Task<bool> WaitForExitAsync(int processId, TimeSpan timeout);

    /// <summary>Starts the runner and waits for its form; null when it appeared, else why it didn't (it is closed then).</summary>
    Task<string?> StartAndConfirmAsync(string exe, TimeSpan timeout);

    void Start(string exe);
}

/// <summary>
/// Swaps the runner's files while it is closed, starts the new build, and puts the old files back when its form doesn't
/// appear. Runs in a copy of the runner's exe: a single-file exe loads its assemblies from its own path when they are
/// first used, so a runner that replaced its own exe would crash at the next one.
/// </summary>
public sealed class UpdateHelper(IRunnerHost host)
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(60);

    public async Task<UpdateResult> RunAsync(UpdatePlan plan)
    {
        var folder = new RunnerFolder(plan.Folder);
        UpdateResult result;
        try
        {
            result = await ApplyAsync(plan, folder).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The new build didn't open and the old files could not all go back (something else holds one of them).
            host.Start(folder.Exe);
            result = new UpdateResult(false, $"{plan.From} could not be put back completely ({ex.Message}). Unzip a release over {plan.Folder}.");
        }

        try
        {
            result.Save(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only the console line is lost.
        }

        return result;
    }

    private async Task<UpdateResult> ApplyAsync(UpdatePlan plan, RunnerFolder folder)
    {
        var what = plan.Kind == UpdateKind.Update ? "The update" : "Rolling back";
        if (!await host.WaitForExitAsync(plan.ProcessId, CloseTimeout).ConfigureAwait(false))
            return new UpdateResult(false, $"{what} to {plan.To} did not happen: {plan.From} did not close in time.");

        // Where the replaced files go. An update keeps them as the previous build, and the build before that waits
        // aside until the new one has opened; after a roll back nothing is kept.
        var aside = folder.Previous + ".old";
        var movedAside = false;
        FolderSwap swap;
        try
        {
            FileMoves.DeleteFolder(aside);
            if (plan.Kind == UpdateKind.Update && Directory.Exists(folder.Previous))
            {
                FileMoves.MoveFolder(folder.Previous, aside);
                movedAside = true;
            }

            swap = plan.Kind == UpdateKind.Update
                ? FolderSwap.Apply(folder.NewFiles, folder.Folder, folder.Previous)
                : FolderSwap.Apply(folder.Previous, folder.Folder, aside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RestorePrevious(folder, aside, movedAside);
            host.Start(folder.Exe);
            return new UpdateResult(false, $"{what} to {plan.To} failed, and {plan.From} is unchanged: {ex.Message}");
        }

        if (await host.StartAndConfirmAsync(folder.Exe, OpenTimeout).ConfigureAwait(false) is { } problem)
        {
            swap.Undo();
            RestorePrevious(folder, aside, movedAside);
            host.Start(folder.Exe);
            return new UpdateResult(false, $"{plan.To} did not open ({problem}), so {plan.From} was put back.");
        }

        try
        {
            FileMoves.DeleteFolder(aside);
            if (plan.Kind == UpdateKind.RollBack)
                FileMoves.DeleteFolder(folder.Previous); // its files are the runner's again
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An old copy stays until the next update deletes it.
        }

        return new UpdateResult(true, plan.Kind == UpdateKind.Update
            ? $"Updated from {plan.From} to {plan.To}. Roll back returns to {plan.From}."
            : $"Rolled back from {plan.From} to {plan.To}.");
    }

    /// <summary>After the swap was undone: the build before this one goes back to <c>previous</c>.</summary>
    private static void RestorePrevious(RunnerFolder folder, string aside, bool movedAside)
    {
        try
        {
            if (Directory.Exists(folder.Previous) && !Directory.EnumerateFiles(folder.Previous, "*", SearchOption.AllDirectories).Any())
                FileMoves.DeleteFolder(folder.Previous);
            if (movedAside)
                FileMoves.MoveFolder(aside, folder.Previous);
            else
                FileMoves.DeleteFolder(aside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The runner itself is back in place; only the build before it may be lost.
        }
    }
}

/// <summary>The real runner: its process and its form, whose title is "GpuBenchRunner v1.4.0".</summary>
public sealed class RunnerHost : IRunnerHost
{
    private const string FormTitle = "GpuBenchRunner v";

    public async Task<bool> WaitForExitAsync(int processId, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            using var limit = new CancellationTokenSource(timeout);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (ArgumentException)
        {
            return true; // already gone
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public async Task<string?> StartAndConfirmAsync(string exe, TimeSpan timeout)
    {
        Process process;
        try
        {
            process = Process.Start(StartInfo(exe)) ?? throw new Win32Exception("no process was started");
        }
        catch (Win32Exception ex)
        {
            return ex.Message;
        }

        using (process)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(500).ConfigureAwait(false);
                process.Refresh();
                if (process.HasExited)
                    return $"it closed by itself with code {process.ExitCode}";
                if (process.MainWindowTitle.StartsWith(FormTitle, StringComparison.Ordinal))
                    return null;
            }

            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Closed meanwhile.
            }

            return $"its window did not appear within {timeout.TotalSeconds:0} seconds";
        }
    }

    public void Start(string exe)
    {
        try
        {
            using var process = Process.Start(StartInfo(exe));
        }
        catch (Win32Exception)
        {
            // Nothing more to do here; the files are in place for the operator to start it.
        }
    }

    private static ProcessStartInfo StartInfo(string exe) =>
        new(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
}
