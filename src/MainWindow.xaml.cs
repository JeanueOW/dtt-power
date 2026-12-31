using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DttPower;

public partial class MainWindow : Window
{
    public const string Caption = "DTT 功耗调节";

    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    Sensors? sensors;
    PowerState? state;
    bool busy, reading;

    public MainWindow()
    {
        InitializeComponent();
        Title = Caption;
        Limit.Minimum = TotalPower.MinCpuWatts;
        Limit.Maximum = TotalPower.MaxCpuWatts;
        MinText.Text = $"{Limit.Minimum} W";
        MaxText.Text = $"{Limit.Maximum} W";

        ReadState();
        if (state != null) ShowState("当前配置");
        Limit.Value = state is { Custom: true } ? state.Watts : 105;
        Render();

        Limit.ValueChanged += (_, _) => Render();
        ApplyButton.Click += async (_, _) =>
        {
            int watts = (int)Limit.Value;
            await Run(step => Power.Apply(watts, step), "已应用");
        };
        RestoreButton.Click += async (_, _) => await Run(Power.Restore, "已恢复默认");
        Closing += (_, e) => e.Cancel = busy; // 中途退出会让 NVIDIA 服务一直停着

        timer.Tick += async (_, _) => await ReadSensors();
        StateChanged += (_, _) => timer.IsEnabled = WindowState != WindowState.Minimized; // 最小化时不读，免得显卡一直醒着
        timer.Start();
        _ = ReadSensors();
    }

    async Task Run(Action<IProgress<string>> work, string done)
    {
        busy = true;
        Render();
        var step = new Progress<string>(text => Say(text));
        string? error = null;
        try
        {
            await Task.Run(() => work(step));
        }
        catch (Exception ex)
        {
            error = ex is NotSupportedException ? ex.Message : $"没有成功：{ex.Message}请重试，还不行就重启电脑。";
        }
        busy = false;

        ReadState();
        if (error != null) Say(error, bad: true);
        else ShowState(done);
        Render();
    }

    void ShowState(string action)
    {
        if (state is null) return;
        string source = !state.Custom && state.Extra == 0 ? "（BIOS 默认）" : "";
        string target = state.Target is int w ? $"合计目标约 {w} W" : "合计目标未知";
        Say($"{action}  ·  CPU {state.Watts} W  ·  {target}{source}");
    }

    void ReadState()
    {
        try
        {
            state = PowerState.Read();
        }
        catch (Exception ex)
        {
            state = null;
            Say(ex.Message, bad: true);
        }
    }

    async Task ReadSensors()
    {
        if (reading) return;
        reading = true;
        var readings = await Task.Run(() => (sensors ??= new Sensors()).Read());
        reading = false;

        // 三个数字都显示整瓦，先分别取整再相加，避免画面上相差 1 W。
        int? cpu = Rounded(readings.Cpu), gpu = Rounded(readings.Gpu);
        CpuText.Text = Watts(cpu);
        GpuText.Text = Watts(gpu);
        GpuLabel.Text = readings.GpuTemp is uint t ? $"显卡 {t}°C" : "显卡";
        TotalText.Text = Watts(cpu + gpu);

        static int? Rounded(double? value) => value is >= 0 and < int.MaxValue ? (int)Math.Round(value.Value) : null;
        static string Watts(int? value) => value is int w ? $"{w} W" : "—";
    }

    void Render()
    {
        int watts = (int)Limit.Value, target = TotalPower.BiosTarget + TotalPower.ExtraFor(watts);
        LimitText.Text = $"{watts} W";
        BudgetText.Text = $"{watts} W + {TotalPower.GpuWatts} W = {watts + TotalPower.GpuWatts} W";
        TargetText.Text = $"约 {target} W";
        ApplyButton.Content = $"应用 {watts} W";

        bool ready = !busy && state != null;
        Limit.IsEnabled = ready;
        ApplyButton.IsEnabled = ready && state!.Extra.HasValue && (state.Watts != watts || state.Mismatch);
        RestoreButton.IsEnabled = ready && (state!.Custom || state.Extra > 0);
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Hidden;

        NoteText.Text = state switch
        {
            { Extra: null } => "无法识别 NVIDIA 配置，恢复默认仅会撤销 DTT 设置。",
            { Mismatch: true } => "当前合计目标与 CPU 档位不匹配，请重新应用或恢复默认。",
            { Extra: > 0 } => "切到静音或平衡模式前，请先恢复默认。",
            _ when state != null && target > TotalPower.BiosTarget => "此档固定显卡参数，切到静音或平衡模式前请先恢复默认。",
            _ => "",
        };
    }

    void Say(string text, bool bad = false)
    {
        StatusText.Text = text;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty,
            bad ? "SystemFillColorCriticalBrush" : "TextFillColorPrimaryBrush");
    }
}
