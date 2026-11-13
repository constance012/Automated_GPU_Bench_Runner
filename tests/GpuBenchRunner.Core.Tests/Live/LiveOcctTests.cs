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
    /// A window narrower than the hardware bar makes OCCT show the bar's scroll bar. The step's scroll must bring the
    /// bar to its right end so the GPU section is fully visible, and the GPU separator must still be found.
    /// </summary>
    [LiveOcctFact]
    public async Task Hardware_bar_scrolls_to_its_right_end_in_a_narrow_window()
    {
        var exe = Environment.GetEnvironmentVariable(LiveOcctFactAttribute.Variable)!;
        var configPath = Path.Combine(Path.GetDirectoryName(exe)!, OcctConfigFile.FileName);
        var backup = File.Exists(configPath) ? await File.ReadAllBytesAsync(configPath) : null;

        try
        {
            CloseOcct();
            Assert.True(OcctConfigFile.SetWindowSize(configPath, 1100, 900), $"{configPath} is missing; open and close OCCT once first.");

            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false })?.Dispose();
            var window = await WindowFinder.WaitForWindowAsync("OCCT - Stability Testing", WindowMatchMode.Contains, TimeSpan.FromSeconds(90));
            await Task.Delay(TimeSpan.FromSeconds(8)); // let the sensors fill the bar

            using (var before = Capture(window.Handle))
            {
                Assert.NotNull(OcctLayout.FindScrollThumb(before)); // the bar overflows: scroll bar shown
                Assert.False(OcctLayout.IsBarScrolledRight(before));
            }

            Assert.True(OcctStep.ScrollHardwareBarRight(window.Handle));

            using var after = Capture(window.Handle);
            Assert.True(OcctLayout.IsBarScrolledRight(after));
            Assert.NotNull(OcctLayout.FindGpuSeparator(after));
            Assert.True(OcctLayout.CropArea(after).Width > 100);
        }
        finally
        {
            CloseOcct();
            if (backup is not null)
                await File.WriteAllBytesAsync(configPath, backup);
        }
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
