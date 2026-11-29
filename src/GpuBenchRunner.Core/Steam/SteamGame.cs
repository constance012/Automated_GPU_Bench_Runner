namespace GpuBenchRunner.Core.Steam;

/// <summary>
/// A game the Game step can run. <paramref name="Id"/> is its short name, used in the file name and the folder
/// (<c>RotTR Benchmark\Galax\Galax_GTX_550_Ti_V2_RotTR_Benchmark_High.png</c>) and saved as the step's
/// <c>game</c> option. <paramref name="GraphicsKey"/> is the game's settings key under <c>HKEY_CURRENT_USER</c>.
/// </summary>
public sealed record SteamGame(string Id, string DisplayName, int AppId, string ExeName, string GraphicsKey)
{
    /// <summary>The exe's name without <c>.exe</c>, which Afterburner's screenshots start with.</summary>
    public string ProcessName => Path.GetFileNameWithoutExtension(ExeName);
}

/// <summary>The three Tomb Raider games of the bench (each one checked on the bench PC: app ID, exe, registry key).</summary>
public static class SteamGames
{
    public static SteamGame TombRaider2013 { get; } =
        new("TR2013", "Tomb Raider (2013)", 203160, "TombRaider.exe", @"Software\Crystal Dynamics\Tomb Raider\Graphics");

    public static SteamGame RiseOfTheTombRaider { get; } =
        new("RotTR", "Rise of the Tomb Raider", 391220, "ROTTR.exe", @"Software\Crystal Dynamics\Rise of the Tomb Raider\Graphics");

    public static SteamGame ShadowOfTheTombRaider { get; } =
        new("SotTR", "Shadow of the Tomb Raider", 750920, "SOTTR.exe", @"Software\Eidos Montreal\Shadow of the Tomb Raider\Graphics");

    public static IReadOnlyList<SteamGame> All { get; } = [TombRaider2013, RiseOfTheTombRaider, ShadowOfTheTombRaider];

    /// <summary>The game with this short name, ignoring case; null for an unknown or empty one.</summary>
    public static SteamGame? Find(string? id) =>
        All.FirstOrDefault(g => g.Id.Equals(id?.Trim(), StringComparison.OrdinalIgnoreCase));
}
