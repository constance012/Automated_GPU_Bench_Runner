namespace GpuBenchRunner.Core.Drivers;

/// <summary>
/// Installs a cached package silently and checks that Windows reports its driver version for the card. NVIDIA's
/// installer runs with <c>-s -noreboot -noeula -clean</c> (its extras were left out when the package was added), AMD's
/// with <c>-install</c>. A package NVIDIA only offers for Windows 8 (309.08) runs in Windows 8 compatibility mode; when
/// an installer fails, it is tried once more in that mode, then the display driver is installed from its .inf with
/// pnputil.
/// </summary>
public static class DriverInstaller
{
    private const string Windows8Layer = "WIN8RTM";

    internal static IReadOnlyList<string> InstallerArguments(DriverVendor vendor) =>
        vendor == DriverVendor.Nvidia ? ["-s", "-noreboot", "-noeula", "-clean"] : ["-install"];

    /// <summary>Installs <paramref name="package"/> for the card and returns the driver version Windows then reports.</summary>
    public static async Task<string> InstallAsync(
        DriverCache cache,
        DriverPackage package,
        string hardwareId,
        Action<string> log,
        CancellationToken cancellationToken)
    {
        var folder = cache.PathOf(package);
        var installer = string.IsNullOrEmpty(package.Installer) ? null : Path.Combine(folder, package.Installer);

        if (installer is not null && File.Exists(installer))
        {
            string?[] layers = package.ForWindows8 ? [Windows8Layer] : [null, Windows8Layer];
            foreach (var layer in layers)
            {
                log(layer is null
                    ? $"Installing {package.Describe()} with its installer (a few minutes; the screen may flicker)."
                    : $"Installing {package.Describe()} with its installer in Windows 8 compatibility mode.");
                var environment = layer is null ? null : new Dictionary<string, string> { ["__COMPAT_LAYER"] = layer };
                var result = await SystemCommands.RunAsync(installer, InstallerArguments(package.Vendor), TimeSpan.FromMinutes(30), cancellationToken,
                    environment, Path.GetDirectoryName(installer), captureOutput: false).ConfigureAwait(false);
                if (Installed(package, hardwareId) is { } version)
                    return version;
                log($"The installer ended with code {result.ExitCode} and the card doesn't report {package.DisplayVersion} yet.");
            }
        }

        log($"Installing {package.Describe()}'s display driver from its .inf files with pnputil.");
        foreach (var inf in DriverImport.DisplayInfs(folder).Where(i => i.HardwareIds.Contains(HardwareIds.Normalize(hardwareId) ?? string.Empty)))
        {
            var result = await SystemCommands.RunAsync(SystemCommands.System32("pnputil.exe"), ["/add-driver", inf.Path, "/install"], TimeSpan.FromMinutes(10), cancellationToken).ConfigureAwait(false);
            if (Installed(package, hardwareId) is { } version)
                return version;
            log($"pnputil: {LastLine(result.Output)}");
        }

        throw new DriverPackageException($"{package.Describe()} could not be installed: the card still doesn't report it. See the console above.");
    }

    /// <summary>The card's driver version when it is the package's, else null.</summary>
    private static string? Installed(DriverPackage package, string hardwareId)
    {
        var adapter = DisplayAdapters.Read().FirstOrDefault(a => a.HardwareId == HardwareIds.Normalize(hardwareId));
        return adapter?.DriverVersion is { } version && System.Version.TryParse(version, out var v) && v == package.ParsedVersion
            ? adapter.DisplayDriverVersion
            : null;
    }

    private static string LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "no output";
}
