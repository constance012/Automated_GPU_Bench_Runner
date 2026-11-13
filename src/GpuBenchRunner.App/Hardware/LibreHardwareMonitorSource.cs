using GpuBenchRunner.Core.Monitoring;
using LibreHardwareMonitor.Hardware;

namespace GpuBenchRunner.App.Hardware;

/// <summary>
/// GPU core temperatures from LibreHardwareMonitor (NVIDIA, AMD and Intel). Reads every GPU except integrated ones
/// (<see cref="GpuReadings.Watched"/>), so an SLI pair or a dual-GPU card reports both GPUs and the watchdog can act
/// on the hottest.
/// </summary>
internal sealed class LibreHardwareMonitorSource : ITemperatureSource
{
    private readonly Computer _computer = new() { IsGpuEnabled = true };
    private readonly object _lock = new();
    private bool _opened;
    private volatile IReadOnlyCollection<string> _integratedNames = [];

    /// <summary>Integrated GPUs from the GPU-Z dump, e.g. "Intel(R) UHD Graphics 730"; these are not watched.</summary>
    public IReadOnlyCollection<string> IntegratedGpuNames
    {
        get => _integratedNames;
        set => _integratedNames = value.ToArray();
    }

    public IReadOnlyList<GpuReading> Read()
    {
        lock (_lock)
        {
            if (!_opened)
            {
                _computer.Open();
                _opened = true;
            }

            var gpus = _computer.Hardware
                .Select(h => (Hardware: h, Vendor: VendorOf(h.HardwareType)))
                .Where(g => g.Vendor is not null)
                .ToList();
            var watched = GpuReadings.Watched(gpus.Select(g => new GpuInfo(g.Hardware.Name, g.Vendor!.Value)).ToList(), _integratedNames);

            // Watched keeps the order and the records of its input, so match them back one by one.
            var temperatures = new List<(string Name, float? Celsius)>();
            var used = new HashSet<IHardware>();
            foreach (var info in watched)
            {
                var hardware = gpus.First(g => !used.Contains(g.Hardware) && g.Hardware.Name == info.Name && g.Vendor == info.Vendor).Hardware;
                used.Add(hardware);
                temperatures.Add((hardware.Name, CoreTemperature(hardware)));
            }

            return GpuReadings.Label(temperatures);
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

    private static float? CoreTemperature(IHardware gpu)
    {
        gpu.Update();
        var sensors = gpu.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
        var core = sensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                   ?? sensors.FirstOrDefault();
        return core?.Value;
    }

    private static GpuVendor? VendorOf(HardwareType type) => type switch
    {
        HardwareType.GpuNvidia => GpuVendor.Nvidia,
        HardwareType.GpuAmd => GpuVendor.Amd,
        HardwareType.GpuIntel => GpuVendor.Intel,
        _ => null,
    };
}
