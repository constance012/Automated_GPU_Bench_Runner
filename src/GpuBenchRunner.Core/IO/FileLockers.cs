using System.Diagnostics;
using System.Text;
using GpuBenchRunner.Core.Capture;

namespace GpuBenchRunner.Core.IO;

/// <summary>Names the processes that hold a file open (Windows Restart Manager), for error messages.</summary>
public static class FileLockers
{
    /// <summary>
    /// The processes holding <paramref name="path"/> open, as "name (PID n)"; empty when none are found or Restart
    /// Manager can't tell. Never throws.
    /// </summary>
    public static IReadOnlyList<string> Find(string path)
    {
        try
        {
            var key = new StringBuilder(NativeMethods.CCH_RM_SESSION_KEY + 1);
            if (NativeMethods.RmStartSession(out var session, 0, key) != 0)
                return [];

            try
            {
                if (NativeMethods.RmRegisterResources(session, 1, [Path.GetFullPath(path)], 0, null, 0, null) != 0)
                    return [];

                uint count = 0;
                var result = NativeMethods.RmGetList(session, out var needed, ref count, null, out _);
                if (result == 0 && needed == 0)
                    return [];
                if (result != NativeMethods.ERROR_MORE_DATA)
                    return [];

                // Another process may open the file in between: leave room for a few more.
                var infos = new NativeMethods.RM_PROCESS_INFO[needed + 4];
                count = (uint)infos.Length;
                if (NativeMethods.RmGetList(session, out _, ref count, infos, out _) != 0)
                    return [];

                return infos.Take((int)count).Select(Describe).ToList();
            }
            finally
            {
                NativeMethods.RmEndSession(session);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException or IOException)
        {
            return [];
        }
    }

    private static string Describe(NativeMethods.RM_PROCESS_INFO info)
    {
        var pid = info.Process.dwProcessId;
        string name;
        try
        {
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            name = string.IsNullOrWhiteSpace(info.strAppName) ? "unknown process" : info.strAppName;
        }

        return $"{name} (PID {pid})";
    }
}
