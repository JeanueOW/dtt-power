using System.Runtime.InteropServices;

namespace DttPower;

readonly record struct Readings(double? Cpu, double? Gpu, uint? GpuTemp);

/// <summary>CPU 整包功耗来自 Windows 的能耗计数器，显卡来自 NVML。读不到的项为空。</summary>
sealed class Sensors
{
    readonly nint query, cpu, gpu;

    public Sensors()
    {
        PdhOpenQueryW(null, 0, out query);
        PdhAddEnglishCounterW(query, @"\Energy Meter(RAPL_Package0_PKG)\Power", 0, out cpu);
        PdhCollectQueryData(query); // 功率要两次采样才算得出来
        try
        {
            if (nvmlInit_v2() == 0) nvmlDeviceGetHandleByIndex_v2(0, out gpu);
        }
        catch (DllNotFoundException) { }
    }

    public Readings Read()
    {
        double? cpuWatts = null, gpuWatts = null;
        uint? temp = null;
        if (PdhCollectQueryData(query) == 0 && PdhGetFormattedCounterValue(cpu, 0x200, 0, out var value) == 0) // PDH_FMT_DOUBLE
            cpuWatts = value.Number / 1000;
        if (gpu != 0)
        {
            if (nvmlDeviceGetPowerUsage(gpu, out uint milliwatts) == 0) gpuWatts = milliwatts / 1000.0;
            if (nvmlDeviceGetTemperature(gpu, 0, out uint celsius) == 0) temp = celsius;
        }
        return new(cpuWatts, gpuWatts, temp);
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    struct PdhValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Number;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, nint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out PdhValue value);
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(nint device, int sensor, out uint celsius);
}
