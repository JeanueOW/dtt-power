# dtt-power

在 Windows 上调节微星 MS-15M1 笔记本的独显档 CPU 功耗上限。拖动滑块即可预览 CPU 和显卡的功耗预算，点击「应用」写入配置，也可以一键恢复 BIOS 默认值。

**[下载 dtt-power.exe](https://github.com/JeanueOW/dtt-power/releases/latest/download/dtt-power.exe)** · [版本说明与 SHA-256](https://github.com/JeanueOW/dtt-power/releases/latest) · [.NET 10 桌面运行时](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)

> [!IMPORTANT]
> 本项目只在 **MSI MS-15M1 / BIOS E15M1IMS.915 / i9-13980HX / RTX 4080 Laptop** 上验证过。请先核对主板型号和 BIOS 版本。其他机型、显卡或固件版本未验证，不建议套用。项目与微星、Intel 和 NVIDIA 均无隶属关系。

<p align="center">
  <img src="src/screenshot.png" alt="dtt-power 界面。滑块预览 150 W，底部显示当前仍为 BIOS 默认 65 W。" width="425">
</p>

## 快速上手

1. 在 Windows x64 上安装 [.NET 10 桌面运行时（Windows x64）](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)，保留厂商提供的 Intel DTT、IPF 和 NVIDIA 平台控制驱动。
2. 将 `dtt-power.exe` 放在可写的独立文件夹中。双击运行并允许管理员权限。打开窗口和拖动滑块都不会修改设置。
3. 在极致性能或手动模式下，选择 **45–150 W** 之间的 CPU 上限，每档 5 W。点击「应用」后等待约 7 秒，以下方的配置回读结果为准。
4. 设置在窗口关闭后仍会保留。切换到静音或平衡模式、更新 BIOS 或删除程序之前，请先点「恢复默认」。

> [!WARNING]
> 调高功耗可能导致温度升高、插电时电池放电或系统不稳定。请在空闲时切换，避免在切换过程中强制结束程序。超过 75 W 时，程序会固定极致性能档的显卡参数，BIOS 临时收回显卡 25 W 动态加速的请求可能失效。出现异常时请先恢复默认。

## 界面里的三个功耗值

在已验证的机器上，显卡温度达到约 65°C 时，Intel DTT 会切到独显档，默认将 CPU 上限设为 65 W。滑块调整的是这个档位，实际功耗还受负载、温度和供电影响。

- **窗口顶部**显示 CPU 封装功耗、显卡功耗及两者的实时合计。屏幕、主板、风扇和供电损耗没有计入。
- **两项上限合计**按所选 CPU 上限和显卡最高 175 W 相加计算。
- **NVIDIA 合计目标**按实测基准估算。CPU 上限超过 75 W 后，每增加 1 W，插电目标也增加 1 W，最多增加 75 W。

| CPU 上限 | 两项上限合计 | NVIDIA 合计目标（估算） |
| ---: | ---: | ---: |
| 65 W（默认） | 240 W | 约 255 W |
| 75 W | 250 W | 约 255 W |
| 105 W | 280 W | 约 285 W |
| 125 W | 300 W | 约 305 W |
| 150 W | 325 W | 约 330 W |

**测试范围**　双负载下曾短时观测到约 150 W + 175 W。尚未验证在显卡达到 65°C 后能持续维持该组合。325 W 已接近测试机 330 W 适配器的额定输出。程序保留 DTT 温控回退，CPU 达到约 90°C 后，DTT 仍可降低 PL1，下限取 65 W 与所选上限中的较小值。

## 系统改动与恢复

| 位置 | 操作 |
| --- | --- |
| `%SystemRoot%\System32\drivers\DriverData\Intel\IPF\dv\override.dv` | 增删 `/shared/export/apat` 动作表。仅调整 `performance_discrete` 和 `manual_discrete` 两档的 CPU 功耗参数，保留其他键。 |
| `HKLM\SYSTEM\CurrentControlSet\Services\nvpcf` | 超过 75 W 时写入 `pcfKeyDynamicParams2x`。降到 75 W 及以下或恢复默认时删除本工具的覆盖值。无法识别的配置会保留。 |

程序不刷写 BIOS，也不修改驱动文件。首次修改已有的原始配置文件前，会将其备份到程序旁的 `backup` 文件夹。应用时会重启 IPF 处理器设备和 NVIDIA 显示服务，合计目标改变时还会重启 NVIDIA 平台控制设备。程序会核对 DTT 加载的动作表和注册表回读值，失败时尝试回退。

- **合计目标与 CPU 档位不匹配**　从旧版升级或更新 NVIDIA 驱动后可能出现。检查当前档位，再点一次「应用」或选择「恢复默认」。
- **提示动作表不匹配**　先确认 BIOS 和驱动版本，请勿跳过校验。若已通过其他工具写入自定义 DTT 动作表，请先用原工具恢复。
- **功耗显示为横线**　相应的 Windows 能耗计数器或 NVIDIA NVML 没有提供读数。

## 从源码编译

使用 Windows x64 和 [.NET 10 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)，在仓库根目录执行以下命令。

```powershell
dotnet run --project tests -c Release
.\build.cmd
```

测试在内存中核对 22 个滑块档位、默认动作表摘要、旧版配置、恢复和异常数据，不写入系统功耗设置。构建完成后，单文件程序位于仓库根目录。编译和测试无需管理员权限，也不需要提供 BIOS 镜像或本机配置备份。

| 源码 | 用途 |
| --- | --- |
| [Msi15M1.cs](src/Msi15M1.cs) | 生成已验证机型的默认动作表 |
| [Dtt.cs](src/Dtt.cs) | 处理 Intel DTT 动作表和 IPF 配置 |
| [TotalPower.cs](src/TotalPower.cs) | 计算、编码和识别 NVIDIA 合计目标 |
| [Power.cs](src/Power.cs) | 应用、核对和回退设置 |
| [Sensors.cs](src/Sensors.cs) | 读取 CPU 和显卡传感器 |
| [MainWindow.xaml](src/MainWindow.xaml) | WPF 界面 |

## 许可与参考

项目使用 [MIT 许可证](LICENSE)。发布程序所含 .NET 组件的许可见 [第三方声明](THIRD-PARTY-NOTICES.txt)。

有关平台功耗分配的背景，可参阅 [Intel DTT 说明](https://www.intel.com/content/www/us/en/support/articles/000102775/processors.html) 和 [NVIDIA Dynamic Boost 说明](https://www.nvidia.com/en-eu/geforce/laptops/max-q-technologies/)。上面的功耗参数来自特定机型的配置和测试。
