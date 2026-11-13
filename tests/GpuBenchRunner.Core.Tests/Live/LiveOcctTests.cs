using System.Diagnostics;
using System.Security.Principal;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Config;
using GpuBenchRunner.Core.Occt;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.Tests.Live;

/// <summary>
/// Runs only when <c>GPUBENCHRUNNER_LIVE_OCCT</c> holds the path to OCCT.exe and the tests run as administrator
/// (OCCT.exe requires it); skipped otherwise, so a normal <c>dotnet test</c> never starts OCCT.
/// </summary>
public sealed class LiveOcctFactAttribute : FactAttribute
{
    public const string Variable = "GPUBENCHRUNNER_LIVE_OCCT";

    public LiveOcctFactAttribute()
    {
        if (!File.Exists(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to OCCT.exe's path to run live OCCT tests.";
        else if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            Skip = "Live OCCT tests need an elevated (administrator) test run, because OCCT.exe requires it.";
    }
}

/// <summary>
/// Live checks against a real OCCT. They never start a stress test; OCCT's config is backed up and restored.
/// Run elevated with: <c>$env:GPUBENCHRUNNER_LIVE_OCCT = 'I:\Tools\OCCT\OCCT.exe'; dotnet test --filter LiveOcct</c>
/// </summary>
public class LiveOcctTests
{
    /// <summary>
    /// A window narrower than the hardware bar (1100 units) makes OCCT show the bar's scroll bar. The step's scroll must bring the
    /// bar to its right end so the GPU section is fully visible, and the GPU separator must still be found.
    /// </summary>
    [LiveOcctFact]
    public void Hardware_bar_scrolls_to_its_right_end_in_a_narrow_window() => RunPerMonitorAware(ScrollInNarrowWindow);

    private static void ScrollInNarrowWindow()
    {
        var exe = Environment.GetEnvironmentVariable(LiveOcctFactAttribute.Variable)!;
        var configPath = Path.Combine(Path.GetDirectoryName(exe)!, OcctConfigFile.FileName);
        var backup = File.Exists(configPath) ? File.ReadAllBytes(configPath) : null;

        try
        {
            CloseOcct();
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false })?.Dispose();
            var window = WindowFinder.WaitForWindowAsync(
                "OCCT - Stability Testing", WindowMatchMode.Contains, TimeSpan.FromSeconds(90)).GetAwaiter().GetResult();
            var scale = WindowCapture.GetScale(window.Handle);

            // 1100 units wide (narrower than the bar's content, so it overflows), at the screen's top-left and as tall as
            // the usable area, so the whole width is on screen at any display scale.
            var area = WindowCapture.GetWorkArea(window.Handle)!.Value;
            WindowCapture.SetBounds(window.Handle, new System.Drawing.Rectangle(area.X, area.Y, (int)(1100 * scale), area.Height));
            Thread.Sleep(TimeSpan.FromSeconds(8)); // let the sensors fill the bar

            using (var before = Capture(window.Handle))
            {
                Keep(before, "before-scroll.png");
                Assert.NotNull(OcctLayout.FindScrollThumb(before, scale)); // the bar overflows: scroll bar shown
                Assert.False(OcctLayout.IsBarScrolledRight(before, scale));
            }

            Assert.True(OcctStep.ScrollHardwareBarRight(window.Handle));

            using var after = Capture(window.Handle);
            Keep(after, "after-scroll.png");
            Assert.True(OcctLayout.IsBarScrolledRight(after, scale));
            Assert.NotNull(OcctLayout.FindGpuSeparator(after, scale));
            Assert.True(OcctLayout.CropArea(after, scale).Width > 100);
        }
        finally
        {
            CloseOcct();
            if (backup is not null)
                File.WriteAllBytes(configPath, backup);
        }
    }

    /// <summary>
    /// Runs <paramref name="body"/> on its own thread made PerMonitorV2 DPI aware. The test host process is not DPI
    /// aware, so on a scaled display (e.g. 150%) Windows would hand it scaled-down window bounds and captures; the
    /// runner app is PerMonitorV2, so this matches what the step sees there.
    /// </summary>
    private static void RunPerMonitorAware(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            DpiAwareness.UsePerMonitorV2OnThisThread();
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.Start();
        thread.Join();
        if (error is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>Folder where the live test keeps what it saw, for checking a failure: %TEMP%\GpuBenchRunnerLive.</summary>
    public static string OutputDir => Path.Combine(Path.GetTempPath(), "GpuBenchRunnerLive");

    private static void Keep(System.Drawing.Bitmap frame, string name)
    {
        Directory.CreateDirectory(OutputDir);
        frame.Save(Path.Combine(OutputDir, name), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static System.Drawing.Bitmap Capture(IntPtr window)
    {
        WindowCapture.BringToFront(window);
        Thread.Sleep(500);
        return WindowCapture.CaptureBitmap(window);
    }

    private static void CloseOcct()
    {
        foreach (var process in Process.GetProcessesByName("OCCTGUI"))
        {
            using (process)
            {
                process.CloseMainWindow();
                if (!process.WaitForExit(10_000))
                    process.Kill(entireProcessTree: true);
            }
        }

        Thread.Sleep(1000);
    }
}
