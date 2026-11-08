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

    /// <summary>Our own run timer in seconds. 0 means the step decides when it is done.</summary>
    public int DurationSeconds { get; set; }

    /// <summary>Text used to find the window to capture.</summary>
    public string WindowTitle { get; set; } = string.Empty;

    public WindowMatchMode WindowMatch { get; set; } = WindowMatchMode.Contains;

    /// <summary>How long to wait for the window to appear, in seconds.</summary>
    public int WindowTimeoutSeconds { get; set; } = 60;

    public string LocalFolder { get; set; } = string.Empty;

    /// <summary>TeraBox folder the PNG is uploaded to, e.g. "/GPU Bench/FurMark".</summary>
    public string CloudFolder { get; set; } = string.Empty;

    /// <summary>Filename without extension; see <see cref="FileNameBuilder"/>.</summary>
    public string FileNameTemplate { get; set; } = string.Empty;

    public CaseStyle CaseStyle { get; set; } = CaseStyle.TitleCase;

    public string BuildOutputPath(CardInfo card) =>
        FileNameBuilder.BuildPath(LocalFolder, FileNameTemplate, card, CaseStyle);
}
