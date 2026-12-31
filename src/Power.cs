using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace DttPower;

/// <summary>DTT 加载的上限和 NVIDIA 保存的配置。后者不代表实测功耗。</summary>
sealed record PowerState(int Watts, bool Custom, int? Extra)
{
    public int? Target => TotalPower.BiosTarget + Extra;

    /// <summary>例如旧版 150 W 档只加了 30 W，或驱动更新清掉了目标。</summary>
    public bool Mismatch => Extra.HasValue && Extra != (Custom ? TotalPower.ExtraFor(Watts) : 0);

    public static PowerState Read()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if (bios?.GetValue("BaseBoardProduct") is not "MS-15M1")
            throw new InvalidOperationException("只适用于主板型号为 MS-15M1 的微星笔记本。");
        return new(Dtt.LoadedWatts(), Dtt.IsCustom(), TotalPower.Extra());
    }
}

static class Power
{
    public static void Apply(int watts, IProgress<string> step)
    {
        if (!Dtt.BiosTableMatches())
            throw new NotSupportedException("BIOS 里的 DTT 表和本工具内置的不同（可能更新过 BIOS），要先更新本工具。没有修改任何设置。");
        Commit(watts, step);
    }

    public static void Restore(IProgress<string> step) => Commit(null, step);

    static void Commit(int? watts, IProgress<string> step)
    {
        PowerState previous = PowerState.Read();
        if (previous.Extra is null && watts.HasValue)
            throw new NotSupportedException("无法识别 NVIDIA 的功耗配置，未修改设置。");
        int? extra = previous.Extra is null ? null : watts is int cpu ? TotalPower.ExtraFor(cpu) : 0;
        byte[]? original = Dtt.Snapshot();
        byte[]? next = Dtt.WithLimit(original, watts);
        if (original != null && !previous.Custom) Dtt.Backup(original);

        // 两项设置一起提交。重启或核对失败时，避免只留下提高后的插电目标。
        bool nvChanged = false;
        bool dvChanged = !original.AsSpan().SequenceEqual(next);
        bool reloading = false;
        try
        {
            if (extra is int value) nvChanged = TotalPower.Write(value);
            if (dvChanged) Dtt.Write(next);
            reloading = true;
            Reload(nvChanged, step);
            if (Dtt.IsCustom() != watts.HasValue || (watts is int w && !Dtt.IsLoaded(w)))
                throw new InvalidOperationException("DTT 加载的动作表与所选配置不一致。");
            if (TotalPower.Extra() != extra)
                throw new InvalidOperationException("NVIDIA 合计功耗目标回读不一致。");
        }
        catch (Exception error)
        {
            step.Report("正在恢复切换前的配置…");
            try
            {
                if (nvChanged) TotalPower.Write(previous.Extra!.Value);
                if (dvChanged && !Dtt.Snapshot().AsSpan().SequenceEqual(original)) Dtt.Write(original);
                if (reloading) Reload(nvChanged, step);
            }
            catch (Exception rollback)
            {
                throw new InvalidOperationException($"{error.Message}回退未完成，{rollback.Message}", error);
            }
            throw;
        }
    }

    static void Reload(bool changed, IProgress<string> step)
    {
        step.Report("正在重启 Intel DTT…");
        try
        {
            Dtt.Reload();
        }
        finally
        {
            step.Report("正在重启 NVIDIA 显示服务…");
            TotalPower.Reload(changed);
        }
    }
}

static class Device
{
    /// <summary>重启某个驱动的设备，让驱动重新读取设置。</summary>
    public static void Restart(string driver)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{driver}\Enum");
        string id = key?.GetValue("0") as string ?? throw new InvalidOperationException($"找不到 {driver} 设备。");
        string pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
        using var process = Process.Start(new ProcessStartInfo(pnputil, ["/restart-device", id]) { CreateNoWindow = true })!;
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"重启 {driver} 设备失败，代码 {process.ExitCode}。");
    }
}
