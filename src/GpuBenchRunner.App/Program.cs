namespace GpuBenchRunner.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Applies ApplicationHighDpiMode=PerMonitorV2 from the csproj so screen captures use physical pixels.
        ApplicationConfiguration.Initialize();

        // A UI exception must never take the runner down mid-job (the tools would be killed with it).
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.ToString(), "GpuBenchRunner: unexpected error", MessageBoxButtons.OK, MessageBoxIcon.Error);

        Application.Run(new MainForm());
    }
}
