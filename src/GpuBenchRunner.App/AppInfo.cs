using System.Reflection;
using System.Security.Principal;
using GpuBenchRunner.Core.Updates;

namespace GpuBenchRunner.App;

internal static class AppInfo
{
    /// <summary>The version and the commit this exe was built from.</summary>
    public static BuildVersion Build { get; } = BuildVersion.Parse(Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion) ?? new BuildVersion(new Version(0, 0, 0), null);

    /// <summary>"v0.1.0".</summary>
    public static string Version { get; } = $"v{Build.Version}";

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
