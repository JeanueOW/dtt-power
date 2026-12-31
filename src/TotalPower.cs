using System.Buffers.Binary;
using System.ServiceProcess;
using Microsoft.Win32;

namespace DttPower;

/// <summary>
/// NVIDIA 的 CPU 与显卡合计功耗目标默认由 BIOS 提供。
/// 如果 nvpcf 驱动的注册表中有 pcfKeyDynamicParams2x，就使用该配置。
/// </summary>
static class TotalPower
{
    // 本机极致性能档的参考组合是 75 + 175 W。255 W 是观测到的调节目标约值，
    // 不是适配器额定功率，也不是注册表中直接写入的绝对瓦数。
    public const int BiosTarget = 255;
    public const int GpuWatts = 175;
    public const int MinCpuWatts = 45;
    public const int MaxCpuWatts = 150;
    const int BaseCpuWatts = 75;
    const int MaxExtra = MaxCpuWatts - BaseCpuWatts;
    const int AcBase = 90;

    const string Key = @"SYSTEM\CurrentControlSet\Services\nvpcf";
    const string Name = "pcfKeyDynamicParams2x";

    /// <summary>超过 75 W 的部分逐瓦加到插电目标。150 W 档加 75 W，覆盖 150 + 175 W。</summary>
    public static int ExtraFor(int cpuWatts) => Math.Clamp(cpuWatts - BaseCpuWatts, 0, MaxExtra);

    /// <summary>无覆盖时为 0。无法识别的配置不当作本工具的设置，避免覆盖或误删。</summary>
    internal static int? Decode(object? value)
    {
        if (value is null) return 0;
        if (value is not byte[] { Length: 49 } data) return null;
        int extra = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(0x19)) / 8 - AcBase;
        return extra is > 0 and <= MaxExtra && data.AsSpan().SequenceEqual(Block(extra)) ? extra : null;
    }

    public static int? Extra()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        return Decode(key?.GetValue(Name));
    }

    /// <summary>返回是否有改动。有改动时要重启 nvpcf 设备才生效。</summary>
    public static bool Write(int extra)
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key, writable: true);
        int old = Decode(key?.GetValue(Name)) ??
            throw new NotSupportedException("NVIDIA 的功耗配置来自其他工具或驱动，未覆盖该配置。");
        if (old == extra) return false;
        if (extra == 0)
        {
            key!.DeleteValue(Name);
            return true;
        }
        if (key == null) throw new InvalidOperationException("没有找到 NVIDIA 平台控制驱动（nvpcf）。");
        key.SetValue(Name, Block(extra), RegistryValueKind.Binary);
        return true;
    }

    /// <summary>重启 NVIDIA 显示服务，使其重新连接 Intel IPF；目标变化时一并重载 nvpcf。</summary>
    public static void Reload(bool device)
    {
        using var service = new ServiceController("NVDisplay.ContainerLocalSystem");
        bool running = service.Status == ServiceControllerStatus.Running;
        var timeout = TimeSpan.FromSeconds(20);
        if (running)
        {
            service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
        }
        try
        {
            if (device) Device.Restart("nvpcf");
        }
        finally
        {
            if (running)
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, timeout);
            }
        }
        Thread.Sleep(2000); // 等它连上 IPF
    }

    /// <summary>和 BIOS 在极致性能模式下给的 49 字节一致，只改插电时的总功耗。功耗单位是 1/8 W。</summary>
    internal static byte[] Block(int extra)
    {
        if (extra is < 0 or > MaxExtra) throw new ArgumentOutOfRangeException(nameof(extra));
        var block = new byte[49];
        new byte[] { 0x23, 0x05, 0x10, 0x1C, 0x01 }.CopyTo(block, 0); // 版本、头长、全局段长、条目长、条目数
        Put(0x05, 90);         // 显卡：基础 60 W 之上再给 90 W，即 150 W
        Put(0x19, AcBase + extra); // 插电，最高 (90 + 75) × 8 = 0x0528
        Put(0x1B, 20);         // 总功耗，电池
        Put(0x1D, 25);         // 动态加速最多 +25 W，即 175 W
        Put(0x21, -5);         // 动态加速最多 -5 W
        return block;

        void Put(int at, int watts) => BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(at), (short)(watts * 8));
    }
}
