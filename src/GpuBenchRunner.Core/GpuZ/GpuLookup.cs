using System.Diagnostics;
using System.Text;
using GpuBenchRunner.Core.Capture;
using GpuBenchRunner.Core.Steps;

namespace GpuBenchRunner.Core.GpuZ;

/// <summary>
/// The Lookup button (v1.3.1): opens the card in TechPowerUp's database the way GPU-Z's own Lookup button does, the
/// board's page when TechPowerUp knows that board, otherwise the GPU's. GPU-Z builds that link with a checksum it alone
/// can make (checked on the bench: the same link without it lands on the database's front page), so the runner opens
/// GPU-Z on the card, presses its Lookup button, and closes it again. When that can't be done, the database's search
/// for the GPU (<see cref="SearchUrl"/>) is the fallback.
/// </summary>
public static class GpuLookup
{
    private const int BM_CLICK = 0x00F5;

    /// <summary>TechPowerUp's GPU database search, e.g. for "GTX 1080 Ti" (checked on the bench: it lists matching GPUs).</summary>
    public static string SearchUrl(string model) =>
        "https://www.techpowerup.com/gpu-specs/?q=" + Uri.EscapeDataString(model.Trim());

    /// <summary>
    /// Starts GPU-Z, switches it to <paramref name="cardName"/> (the discrete card, as the GPU-Z step does), presses its
    /// Lookup button and closes it. False when its window or the button wasn't found; GPU-Z is closed either way.
    /// </summary>
    public static async Task<bool> PressGpuZLookupAsync(string gpuzExe, string windowTitle, string? cardName, Action<string>? progress, CancellationToken cancellationToken)
    {
        using var process = Process.Start(new ProcessStartInfo(gpuzExe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(gpuzExe) ?? string.Empty,
        }) ?? throw new InvalidOperationException($"Could not start {gpuzExe}.");

        try
        {
            var window = await WindowFinder.WaitForWindowAsync(windowTitle, Config.WindowMatchMode.Contains, TimeSpan.FromSeconds(60),
                process.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken).ConfigureAwait(false); // let it read the card

            if (!string.IsNullOrWhiteSpace(cardName))
            {
                foreach (var combo in ComboBoxControl.FindAll(window.Handle))
                {
                    var index = GpuZStep.FindCard(combo.Items, cardName);
                    if (index < 0)
                        continue;
                    if (combo.SelectedIndex != index)
                    {
                        combo.Select(index);
                        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                    }

                    break;
                }
            }

            if (FindButton(window.Handle, "Lookup") is not { } button)
                return false;

            progress?.Invoke("Pressing GPU-Z's Lookup button.");
            NativeMethods.SendMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false); // GPU-Z hands the link to the browser
            return true;
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(5000))
                        process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }
    }

    /// <summary>A button among <paramref name="window"/>'s children whose text is <paramref name="text"/> (ignoring case and "&amp;").</summary>
    private static IntPtr? FindButton(IntPtr window, string text)
    {
        IntPtr? found = null;
        NativeMethods.EnumChildWindows(window, (child, _) =>
        {
            var className = new StringBuilder(64);
            NativeMethods.GetClassName(child, className, className.Capacity);
            if (className.ToString().Equals("Button", StringComparison.OrdinalIgnoreCase)
                && WindowFinder.GetTitle(child).Replace("&", string.Empty, StringComparison.Ordinal).Trim().Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                found = child;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }
}
