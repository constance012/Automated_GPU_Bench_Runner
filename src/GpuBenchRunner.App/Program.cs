namespace GpuBenchRunner.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Applies ApplicationHighDpiMode=PerMonitorV2 from the csproj so screen captures use physical pixels.
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
