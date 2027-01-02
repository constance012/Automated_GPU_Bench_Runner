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
    private Computer _computer = NewComputer();
    private readonly object _lock = new();
    private bool _opened;
    private volatile bool _findAgain;
    private volatile IReadOnlyCollection<string> _integratedNames = [];

    /// <summary>Integrated GPUs from the GPU-Z dump, e.g. "Intel(R) UHD Graphics 730"; these are not watched.</summary>
    public IReadOnlyCollection<string> IntegratedGpuNames
    {
        get => _integratedNames;
        set => _integratedNames = value.ToArray();
    }

    /// <summary>
    /// Looks for the GPUs again at the next reading. LibreHardwareMonitor only looks when it opens, and finds no card
    /// without its driver, so the watchdog would miss one whose driver was installed since.
    /// </summary>
    public void FindGpusAgain() => _findAgain = true;

    public IReadOnlyList<GpuReading> Read()
    {
        lock (_lock)
        {
            if (_findAgain)
            {
                _findAgain = false;
                if (_opened)
                    _computer.Close();
                _opened = false;
                _computer = NewComputer();
            }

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
            var sensors = new List<GpuSensors>();
            var used = new HashSet<IHardware>();
            foreach (var info in watched)
            {
                var hardware = gpus.First(g => !used.Contains(g.Hardware) && g.Hardware.Name == info.Name && g.Vendor == info.Vendor).Hardware;
                used.Add(hardware);
                hardware.Update();
                sensors.Add(new GpuSensors(hardware.Name, CoreTemperature(hardware), CoreLoad(hardware), Fan(hardware, SensorType.Fan), Fan(hardware, SensorType.Control)));
            }

            return GpuReadings.Label(sensors);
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

    private static Computer NewComputer() => new() { IsGpuEnabled = true };

    private static float? CoreTemperature(IHardware gpu)
    {
        var sensors = gpu.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
        var core = sensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                   ?? sensors.FirstOrDefault();
        return core?.Value;
    }

    /// <summary>The GPU's core load in %, "GPU Core" else the first load sensor.</summary>
    private static float? CoreLoad(IHardware gpu)
    {
        var loads = gpu.Sensors.Where(s => s.SensorType == SensorType.Load && s.Value.HasValue).ToList();
        return (loads.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase)) ?? loads.FirstOrDefault())?.Value;
    }

    /// <summary>
    /// The first fan's speed: <see cref="SensorType.Fan"/> in RPM, <see cref="SensorType.Control"/> in %. Null when the
    /// card reports none (a passive card, or a fan LibreHardwareMonitor can't read).
    /// </summary>
    private static float? Fan(IHardware gpu, SensorType type) =>
        gpu.Sensors.Where(s => s.SensorType == type && s.Value.HasValue).OrderBy(s => s.Index).FirstOrDefault()?.Value;

    private static GpuVendor? VendorOf(HardwareType type) => type switch
    {
        HardwareType.GpuNvidia => GpuVendor.Nvidia,
        HardwareType.GpuAmd => GpuVendor.Amd,
        HardwareType.GpuIntel => GpuVendor.Intel,
        _ => null,
    };
}
