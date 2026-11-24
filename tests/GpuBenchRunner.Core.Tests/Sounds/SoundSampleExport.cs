using GpuBenchRunner.Core.Sounds;
using Xunit.Abstractions;

namespace GpuBenchRunner.Core.Tests.Sounds;

/// <summary>Runs only when <c>GPUBENCHRUNNER_SOUND_SAMPLES</c> names a folder; skipped otherwise.</summary>
public sealed class SoundSamplesFactAttribute : FactAttribute
{
    public const string FolderVariable = "GPUBENCHRUNNER_SOUND_SAMPLES";

    public SoundSamplesFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FolderVariable)))
            Skip = $"Set {FolderVariable} to a folder to write the sample WAVs.";
    }
}

/// <summary>
/// Writes every alert sound as a WAV, made exactly as the runner makes them, to try on the bench speakers:
/// <c>$env:GPUBENCHRUNNER_SOUND_SAMPLES = "$PWD\artifacts\sound-samples"; dotnet test --filter SoundSampleExport</c>
/// (a full path: the tests run in their output folder).
/// </summary>
public class SoundSampleExport(ITestOutputHelper output)
{
    [SoundSamplesFact]
    public void Write_the_sample_WAVs()
    {
        var folder = Path.GetFullPath(Environment.GetEnvironmentVariable(SoundSamplesFactAttribute.FolderVariable)!);
        Directory.CreateDirectory(folder);

        var number = 1;
        foreach (var sound in AlertSounds.All)
        {
            var path = Path.Combine(folder, $"{number++}-{sound}.wav");
            var samples = AlertSounds.Render(sound);
            WavFile.Save(path, samples);
            output.WriteLine($"{path} ({(double)samples.Length / SoundSynth.SampleRate:0.00} s)");
        }

        var all = Path.Combine(folder, "0-All-in-turn.wav");
        WavFile.Save(all, AlertSounds.RenderAll(1.5));
        output.WriteLine(all);
    }
}
