using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.App;

/// <summary>
/// All the helper shows while the runner is closed: a small window that swaps the files and closes. Started with
/// <see cref="UpdatePlan.Argument"/> from a copy of the runner's exe.
/// </summary>
internal sealed class UpdateWindow : Form
{
    public UpdateWindow(UpdatePlan plan)
    {
        // Not "GpuBenchRunner v…": that title is how the helper knows the new runner's form.
        Text = "GpuBenchRunner update";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10f);
        ClientSize = new Size(440, 96);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ControlBox = false;
        Padding = new Padding(16);

        Controls.Add(new Label { Text = $"{(plan.Kind == UpdateKind.Update ? "Updating to" : "Going back to")} {plan.To}…", Dock = DockStyle.Fill });
        Controls.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Bottom, Height = 16 });

        Shown += async (_, _) =>
        {
            await Task.Run(() => new UpdateHelper(new RunnerHost()).RunAsync(plan));
            Close();
        };
    }
}
