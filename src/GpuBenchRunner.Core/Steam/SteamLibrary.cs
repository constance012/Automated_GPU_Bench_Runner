using Microsoft.Win32;

namespace GpuBenchRunner.Core.Steam;

/// <summary>
/// Finds Steam and its installed games: Steam's exe from its registry key, its library folders from
/// <c>steamapps\libraryfolders.vdf</c>, and a game's folder from <c>appmanifest_&lt;app ID&gt;.acf</c> in the library
/// that holds it, so a game moved to another library is still found.
/// </summary>
public static class SteamLibrary
{
    /// <summary>Steam's exe from <c>HKCU\Software\Valve\Steam</c> (<c>SteamExe</c>, else <c>SteamPath</c>), when it exists.</summary>
    public static string? FindSteamExe()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamExe") is string exe && File.Exists(exe))
            return Path.GetFullPath(exe);
        if (key?.GetValue("SteamPath") is string folder && File.Exists(Path.Combine(folder, "steam.exe")))
            return Path.GetFullPath(Path.Combine(folder, "steam.exe"));
        return null;
    }

    /// <summary>The library folders listed in <c>libraryfolders.vdf</c>, Steam's own folder first; never throws.</summary>
    public static IReadOnlyList<string> LibraryFolders(string steamDir)
    {
        var folders = new List<string> { steamDir };
        try
        {
            var path = Path.Combine(steamDir, "steamapps", "libraryfolders.vdf");
            if (File.Exists(path))
                folders.AddRange(LibraryPaths(File.ReadAllText(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            // Steam's own folder is still searched.
        }

        return folders
            .Select(f => Path.GetFullPath(f).TrimEnd('\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The <c>path</c> of every library in a <c>libraryfolders.vdf</c> text.</summary>
    public static IReadOnlyList<string> LibraryPaths(string libraryFoldersVdf)
    {
        var root = Vdf.Parse(libraryFoldersVdf);
        var list = root["libraryfolders"] ?? root.Children.FirstOrDefault();
        return list?.Children
            .Select(entry => entry.Get("path"))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToList() ?? [];
    }

    /// <summary>The <c>installdir</c> of an <c>appmanifest_*.acf</c> text, or null.</summary>
    public static string? InstallDir(string appManifestAcf) =>
        Vdf.Parse(appManifestAcf)["AppState"]?.Get("installdir") is { Length: > 0 } dir ? dir : null;

    /// <summary>The game's exe in the first library whose manifest names it, when the exe is there; else null.</summary>
    public static string? FindGameExe(string steamDir, SteamGame game)
    {
        foreach (var library in LibraryFolders(steamDir))
        {
            try
            {
                var manifest = Path.Combine(library, "steamapps", $"appmanifest_{game.AppId}.acf");
                if (!File.Exists(manifest) || InstallDir(File.ReadAllText(manifest)) is not { } dir)
                    continue;
                var exe = Path.Combine(library, "steamapps", "common", dir, game.ExeName);
                if (File.Exists(exe))
                    return exe;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                // Try the next library.
            }
        }

        return null;
    }
}
