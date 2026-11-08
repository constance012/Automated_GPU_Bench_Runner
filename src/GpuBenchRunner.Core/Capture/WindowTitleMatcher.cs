using System.Text.RegularExpressions;
using GpuBenchRunner.Core.Config;

namespace GpuBenchRunner.Core.Capture;

/// <summary>Compares a window title with the configured pattern. Pure logic, no Win32.</summary>
public static class WindowTitleMatcher
{
    public static bool IsMatch(string? title, string pattern, WindowMatchMode mode)
    {
        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(pattern))
            return false;

        return mode switch
        {
            WindowMatchMode.Contains => title.Contains(pattern, StringComparison.OrdinalIgnoreCase),
            WindowMatchMode.Equals => string.Equals(title.Trim(), pattern.Trim(), StringComparison.OrdinalIgnoreCase),
            WindowMatchMode.Regex => Regex.IsMatch(title, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(250)),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }
}
