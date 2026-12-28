using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Applies ApplicationHighDpiMode=PerMonitorV2 from the csproj so screen captures use physical pixels.
        ApplicationConfiguration.Initialize();

        // A UI exception must never take the runner down mid-job (the tools would be killed with it).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.ToString(), "GpuBenchRunner: unexpected error", MessageBoxButtons.OK, MessageBoxIcon.Error);

        // A copy of the exe swaps the runner's files for an update or a roll back while the runner is closed.
        if (args is [UpdatePlan.Argument, var planPath])
        {
            if (UpdatePlan.Load(planPath) is { } plan)
                Application.Run(new UpdateWindow(plan));
            return;
        }

        Application.Run(new MainForm());
    }
}
