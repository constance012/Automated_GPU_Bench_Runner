using System.Reflection;
using System.Security.Principal;

namespace GpuBenchRunner.App;

internal static class AppInfo
{
    /// <summary>"v0.1.0", from the assembly's informational version without the "+commit" suffix.</summary>
    public static string Version { get; } = "v" + (Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        .Split('+')[0] ?? "0.0.0");

    public static bool IsElevated { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Time since the process started, for the console's start line.</summary>
    public static TimeSpan SinceStart
    {
        get
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            return DateTime.Now - process.StartTime;
        }
    }
}
