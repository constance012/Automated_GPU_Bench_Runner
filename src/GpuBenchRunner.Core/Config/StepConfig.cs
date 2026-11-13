using GpuBenchRunner.Core.Naming;

namespace GpuBenchRunner.Core.Config;

/// <summary>How <see cref="StepConfig.WindowTitle"/> is compared with a window's title.</summary>
public enum WindowMatchMode
{
    Contains,
    Equals,
    Regex,
}

/// <summary>Settings for one benchmark step (GPU-Z, FurMark 2, OCCT, Heaven).</summary>
public sealed class StepConfig
{
    /// <summary>Stable id used by code: "gpuz", "furmark", "occt", "heaven".</summary>
    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether the step's checkbox starts checked in the UI.</summary>
    public bool Enabled { get; set; } = true;

    public string ExePath { get; set; } = string.Empty;

    public string Args { get; set; } = string.Empty;

    /// <summary>
    /// FurMark only for now: VSync on caps the frame rate at the monitor's refresh rate (60 FPS on the bench), which
    /// can keep a fast GPU from full load. Off by default; set from the form's checkbox.
    /// </summary>
    public bool Vsync { get; set; }

    /// <summary>
    /// Step-specific settings picked on the form, e.g. Heaven's <c>api</c>, <c>quality</c>, <c>tessellation</c> or
    /// OCCT's <c>memoryPercent</c>. Merged key by key from config.local.json like everything else.
    /// </summary>
    public Dictionary<string, string> Options { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads an option, falling back to <paramref name="fallback"/> when it is missing or blank.</summary>
    public string GetOption(string key, string fallback) =>
        Options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    /// <summary>Our own run timer in seconds. 0 means the step decides when it is done.</summary>
    public int DurationSeconds { get; set; }

    /// <summary>Text used to find the window to capture.</summary>
    public string WindowTitle { get; set; } = string.Empty;

    public WindowMatchMode WindowMatch { get; set; } = WindowMatchMode.Contains;

    /// <summary>How long to wait for the window to appear, in seconds.</summary>
    public int WindowTimeoutSeconds { get; set; } = 60;

    /// <summary>The step's folder under the master folder, e.g. <c>D:\GpuBench\FurMark</c>.</summary>
    public string LocalFolder { get; set; } = string.Empty;

    /// <summary>
    /// Subfolder of <see cref="LocalFolder"/> the PNG goes in, e.g. <c>{model}</c> (→ <c>GTX 750</c>) or
    /// <c>{brand}</c> for GPU-Z. Empty saves straight into <see cref="LocalFolder"/>.
    /// See <see cref="FileNameBuilder.BuildFolderName"/>.
    /// </summary>
    public string SubfolderTemplate { get; set; } = string.Empty;

    /// <summary>Filename without extension; see <see cref="FileNameBuilder"/>.</summary>
    public string FileNameTemplate { get; set; } = string.Empty;

    public CaseStyle CaseStyle { get; set; } = CaseStyle.AsTyped;

    /// <summary>Final path in the synced folder: <c>LocalFolder\Subfolder\FileName.png</c>.</summary>
    public string BuildOutputPath(CardInfo card)
    {
        if (string.IsNullOrWhiteSpace(LocalFolder))
            throw new ArgumentException($"{Id}: localFolder is empty.");
        return Path.Combine(LocalFolder, BuildRelativeOutputPath(card));
    }

    /// <summary><c>Subfolder\FileName.png</c> (or just the file name without a subfolder template).</summary>
    public string BuildRelativeOutputPath(CardInfo card)
    {
        var fileName = FileNameBuilder.BuildFileName(FileNameTemplate, card, CaseStyle);
        return string.IsNullOrWhiteSpace(SubfolderTemplate)
            ? fileName
            : Path.Combine(FileNameBuilder.BuildFolderName(SubfolderTemplate, card), fileName);
    }
}
