namespace GpuBenchRunner.Core.Sounds;

/// <summary>
/// Matches the chosen playback device across card swaps. On the bench the sound goes to the TV through the tested
/// card's HDMI audio, so every card brings its own device with a new Windows ID, named for the TV and the driver:
/// "SAMSUNG (NVIDIA High Definition Audio)", then "SAMSUNG (AMD High Definition Audio Device)". The choice is kept
/// as the name without the driver part ("SAMSUNG").
/// </summary>
public static class AudioDeviceNames
{
    /// <summary>
    /// The device's name without its last part in brackets: "SAMSUNG (NVIDIA High Definition Audio)" → "SAMSUNG",
    /// "Speakers (Realtek(R) Audio)" → "Speakers". A name without one is kept whole.
    /// </summary>
    public static string WithoutDriver(string friendlyName)
    {
        var name = friendlyName.Trim();
        if (!name.EndsWith(')'))
            return name;

        var depth = 0;
        for (var i = name.Length - 1; i >= 0; i--)
        {
            if (name[i] == ')')
                depth++;
            else if (name[i] == '(' && --depth == 0)
                return i > 0 && name[..i].Trim() is { Length: > 0 } kept ? kept : name;
        }

        return name;
    }

    /// <summary>
    /// The first of <paramref name="friendlyNames"/> that is <paramref name="chosen"/> (a name without its driver part),
    /// ignoring case; null when <paramref name="chosen"/> is empty (Windows' default) or no device matches.
    /// </summary>
    public static string? Find(string chosen, IEnumerable<string> friendlyNames)
    {
        if (string.IsNullOrWhiteSpace(chosen))
            return null;
        var wanted = chosen.Trim();
        return friendlyNames.FirstOrDefault(n =>
            WithoutDriver(n).Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
            n.Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }
}
