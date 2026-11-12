using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.Steps;

/// <summary>
/// GPU-Z: launch, wait for the "TechPowerUp GPU-Z" window, make sure the discrete card is selected (not an
/// integrated GPU), let the Graphics Card tab fill in, capture, close.
/// </summary>
/// <param name="discreteCardName">GPU-Z's name for the card under test, from the dump; null skips the card check.</param>
public sealed class GpuZStep(string? discreteCardName) : IBenchmarkStep
{
    /// <summary>Time for GPU-Z to read clocks and fill the tab when <c>durationSeconds</c> is 0.</summary>
    public static readonly TimeSpan DefaultSettleTime = TimeSpan.FromSeconds(3);

    public string Id => "gpuz";

    public string DisplayName => "GPU-Z";

    public Task LaunchAsync(StepContext context, CancellationToken cancellationToken)
    {
        StepProcess.Start(context);
        return Task.CompletedTask;
    }

    public async Task WaitReadyAsync(StepContext context, CancellationToken cancellationToken)
    {
        var config = context.Config;
        var window = await WindowFinder.WaitForWindowAsync(
            config.WindowTitle, config.WindowMatch, TimeSpan.FromSeconds(config.WindowTimeoutSeconds),
            context.MainProcess?.Id, cancellationToken: cancellationToken).ConfigureAwait(false);
        context.MainWindow = window.Handle;
        context.Info($"Window found: \"{window.Title}\".");
    }

    public Task StartAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.ThrowIfCrashed();
        if (string.IsNullOrWhiteSpace(discreteCardName))
        {
            context.Warn("No GPU-Z dump card name; the card GPU-Z shows first is captured.");
            return Task.CompletedTask;
        }

        foreach (var combo in ComboBoxControl.FindAll(context.MainWindow))
        {
            var items = combo.Items;
            var index = FindCard(items, discreteCardName);
            if (index < 0)
                continue;

            if (combo.SelectedIndex == index)
            {
                context.Info($"Card selected: {items[index]}.");
            }
            else
            {
                combo.Select(index);
                context.Info($"Switched GPU-Z to the discrete card: {items[index]}.");
            }

            return Task.CompletedTask;
        }

        context.Warn($"Could not find \"{discreteCardName}\" in GPU-Z's card list; capturing the card it shows.");
        return Task.CompletedTask;
    }

    public Task WaitDoneAsync(StepContext context, CancellationToken cancellationToken)
    {
        var settle = context.Config.DurationSeconds > 0
            ? TimeSpan.FromSeconds(context.Config.DurationSeconds)
            : DefaultSettleTime;
        return context.WaitWatchingAsync(settle, cancellationToken);
    }

    public Task<string> CaptureAsync(StepContext context, CancellationToken cancellationToken)
    {
        context.ThrowIfCrashed();
        return WindowCapture.CaptureToPngAsync(context.MainWindow, context.OutputPath, cancellationToken: cancellationToken);
    }

    public Task CloseAsync(StepContext context, CancellationToken cancellationToken) =>
        StepProcess.CloseGracefullyAsync(context, TimeSpan.FromSeconds(5), cancellationToken);

    /// <summary>Index of the item that names the card (exact match first, then containment), or -1.</summary>
    internal static int FindCard(IReadOnlyList<string> items, string cardName)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Trim().Equals(cardName.Trim(), StringComparison.OrdinalIgnoreCase))
                return i;
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Contains(cardName.Trim(), StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }
}
