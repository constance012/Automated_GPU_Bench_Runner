using GpuBenchRunner.Core.Monitoring;
using LibreHardwareMonitor.Hardware;

namespace GpuBenchRunner.App.Hardware;

/// <summary>
/// GPU core temperature from LibreHardwareMonitor (NVIDIA, AMD and Intel). Prefers the GPU whose name matches the
/// card from the GPU-Z dump, otherwise the first NVIDIA or AMD GPU, otherwise any GPU.
/// </summary>
internal sealed class LibreHardwareMonitorSource : ITemperatureSource
{
    private readonly Computer _computer = new() { IsGpuEnabled = true };
    private readonly object _lock = new();
    private IHardware? _gpu;
    private bool _opened;

    /// <summary>The card to prefer, e.g. "NVIDIA GeForce GTX 1080 Ti" from the GPU-Z dump.</summary>
    public string? PreferredGpuName { get; set; }

    public string? GpuName => _gpu?.Name;

    public float? ReadCelsius()
    {
        lock (_lock)
        {
            if (!_opened)
            {
                _computer.Open();
                _opened = true;
            }

            _gpu = PickGpu();
            if (_gpu is null)
                return null;

            _gpu.Update();
            var sensors = _gpu.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
            var core = sensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                       ?? sensors.FirstOrDefault();
            return core?.Value;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_opened)
                _computer.Close();
            _opened = false;
        }
    }

    private IHardware? PickGpu()
    {
        var gpus = _computer.Hardware
            .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .ToList();

        if (!string.IsNullOrWhiteSpace(PreferredGpuName))
        {
            var match = gpus.FirstOrDefault(g => g.Name.Equals(PreferredGpuName, StringComparison.OrdinalIgnoreCase))
                        ?? gpus.FirstOrDefault(g => g.Name.Contains(PreferredGpuName, StringComparison.OrdinalIgnoreCase)
                                                    || PreferredGpuName.Contains(g.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        return gpus.FirstOrDefault(g => g.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd)
               ?? gpus.FirstOrDefault();
    }
}
