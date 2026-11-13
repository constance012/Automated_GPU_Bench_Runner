namespace GpuBenchRunner.Core.Capture;

/// <summary>
/// Window bounds and screen pixels only agree on scaled displays when the process is per-monitor DPI aware.
/// The WinForms app sets this via <c>ApplicationHighDpiMode=PerMonitorV2</c>; this helper covers other hosts.
/// </summary>
public static class DpiAwareness
{
    public static bool IsPerMonitorAware =>
        NativeMethods.GetAwarenessFromDpiAwarenessContext(NativeMethods.GetThreadDpiAwarenessContext())
        == NativeMethods.DPI_AWARENESS_PER_MONITOR_AWARE;

    /// <summary>
    /// Makes the process PerMonitorV2 aware if it is not already. Must run before any window is created;
    /// returns false if awareness could not be set (for example it was already fixed to another mode).
    /// </summary>
    public static bool EnsurePerMonitorV2()
    {
        if (IsPerMonitorAware)
            return true;

        return NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)
               || IsPerMonitorAware;
    }

    /// <summary>
    /// Makes only the calling thread PerMonitorV2 aware, for hosts whose process awareness is already fixed (e.g. the
    /// test host). Positions and captures made on this thread then use real pixels.
    /// </summary>
    public static void UsePerMonitorV2OnThisThread() =>
        NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
}
