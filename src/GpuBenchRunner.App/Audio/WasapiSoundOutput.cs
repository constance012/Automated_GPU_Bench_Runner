using GpuBenchRunner.Core.Sounds;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GpuBenchRunner.App.Audio;

/// <summary>
/// Plays the alert sounds through WASAPI (shared mode) on the chosen playback device, whatever Windows' default is.
/// The mono 44.1 kHz samples are resampled and spread to the device's own format (an HDMI TV is usually 48 kHz
/// stereo). The device is looked up again for every sound, since a card swap replaces the HDMI audio device.
/// </summary>
internal sealed class WasapiSoundOutput : ISoundOutput
{
    /// <summary>The friendly names of the active playback devices ("SAMSUNG (NVIDIA High Definition Audio)").</summary>
    public static IReadOnlyList<string> ActiveDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        var names = new List<string>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
                names.Add(device.FriendlyName);
        }

        return names;
    }

    /// <summary>Windows' default playback device's friendly name, or null when there is none.</summary>
    public static string? DefaultDevice()
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            return null;
        using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return device.FriendlyName;
    }

    public Task PlayAsync(float[] samples, string device, CancellationToken cancellationToken) =>
        Task.Run(() => PlayOnDeviceAsync(samples, device, cancellationToken), cancellationToken);

    private static async Task PlayOnDeviceAsync(float[] samples, string device, CancellationToken cancellationToken)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var endpoint = Pick(enumerator, device) ?? throw new InvalidOperationException("no playback device is connected");

        var mix = endpoint.AudioClient.MixFormat;
        ISampleProvider source = new SamplesProvider(samples);
        if (mix.SampleRate != SoundSynth.SampleRate)
            source = new WdlResamplingSampleProvider(source, mix.SampleRate);
        if (mix.Channels > 1)
            source = new SpreadToChannels(source, mix.Channels);

        using var output = new WasapiOut(endpoint, AudioClientShareMode.Shared, useEventSync: true, latency: 100);
        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) => stopped.TrySetResult(e.Exception);
        output.Init(new SampleToWaveProvider(source));
        output.Play();

        Exception? error;
        using (cancellationToken.Register(output.Stop))
            error = await stopped.Task.ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        if (error is not null)
            throw new InvalidOperationException($"playing on {endpoint.FriendlyName} failed: {error.Message}", error);
    }

    /// <summary>The chosen device when it is connected, else Windows' default, else none.</summary>
    private static MMDevice? Pick(MMDeviceEnumerator enumerator, string chosen)
    {
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
            var name = AudioDeviceNames.Find(chosen, devices.Select(d => d.FriendlyName));
            MMDevice? match = null;
            foreach (var device in devices)
            {
                if (match is null && device.FriendlyName == name)
                    match = device;
                else
                    device.Dispose();
            }

            if (match is not null)
                return match;
        }

        return enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
            : null;
    }

    /// <summary>The sound's samples, then a tenth of a second of silence so the device plays the end before it stops.</summary>
    private sealed class SamplesProvider(float[] samples) : ISampleProvider
    {
        private readonly int _length = samples.Length + SoundSynth.SampleRate / 10;
        private int _position;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundSynth.SampleRate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, _length - _position);
            for (var i = 0; i < n; i++, _position++)
                buffer[offset + i] = _position < samples.Length ? samples[_position] : 0f;
            return n;
        }
    }

    /// <summary>A mono source played on every channel of the device (stereo, or a receiver's 5.1).</summary>
    private sealed class SpreadToChannels(ISampleProvider mono, int channels) : ISampleProvider
    {
        private float[] _buffer = [];

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(mono.WaveFormat.SampleRate, channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var frames = count / channels;
            if (_buffer.Length < frames)
                _buffer = new float[frames];
            var read = mono.Read(_buffer, 0, frames);
            for (var f = 0; f < read; f++)
            {
                for (var c = 0; c < channels; c++)
                    buffer[offset + f * channels + c] = _buffer[f];
            }

            return read * channels;
        }
    }
}
