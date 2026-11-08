using System.Text;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Capture;

public sealed record WindowInfo(IntPtr Handle, string Title, int ProcessId);

/// <summary>Finds top-level visible windows by title, optionally restricted to one process.</summary>
public static class WindowFinder
{
    public static IReadOnlyList<WindowInfo> FindAll(string pattern, WindowMatchMode mode, int? processId = null)
    {
        var result = new List<WindowInfo>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
                return true;

            var title = GetTitle(hWnd);
            if (!WindowTitleMatcher.IsMatch(title, pattern, mode))
                return true;

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (processId is null || processId.Value == (int)pid)
                result.Add(new WindowInfo(hWnd, title, (int)pid));

            return true;
        }, IntPtr.Zero);

        return result;
    }

    public static WindowInfo? FindFirst(string pattern, WindowMatchMode mode, int? processId = null) =>
        FindAll(pattern, mode, processId).FirstOrDefault();

    /// <summary>Polls until a matching window appears; throws <see cref="TimeoutException"/> after <paramref name="timeout"/>.</summary>
    public static async Task<WindowInfo> WaitForWindowAsync(
        string pattern,
        WindowMatchMode mode,
        TimeSpan timeout,
        int? processId = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        var poll = pollInterval ?? TimeSpan.FromMilliseconds(500);
        var deadline = DateTime.UtcNow + timeout;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var found = FindFirst(pattern, mode, processId);
            if (found is not null)
                return found;

            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException($"No window matching '{pattern}' ({mode}) appeared within {timeout.TotalSeconds:0} s.");

            await Task.Delay(poll, cancellationToken).ConfigureAwait(false);
        }
    }

    public static string GetTitle(IntPtr hWnd)
    {
        var length = NativeMethods.GetWindowTextLength(hWnd);
        if (length <= 0)
            return string.Empty;

        var sb = new StringBuilder(length + 1);
        NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
