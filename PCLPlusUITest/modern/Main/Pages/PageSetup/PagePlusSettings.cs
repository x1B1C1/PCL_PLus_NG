// SPDX-License-Identifier: MPL-2.0
// PCL‑Plus 业务设置页：由 PCL Living Fork 的原生设置组件承载，只包含 Plus 内核业务项。
#nullable enable
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PCLPlus.Core.Hosting;
using PCLPlus.Core.Settings;
using PCLPlus.Core.Update;

namespace PCL;

public sealed class PagePlusSettings : GlassWorkspacePage
{
    private readonly StackPanel _sections = new() { Margin = new Thickness(25, 16, 25, 20) };
    private readonly TextBlock _accessState;
    private readonly TextBlock _networkState;
    private readonly TextBlock _channelNote;
    private readonly TextBlock _version;
    private ComboBox _channel = null!;
    private PasswordBox _key = null!;
    private TextBox _port = null!;
    private CheckBox _verbose = null!;
    private bool _reading;

    internal PagePlusSettings()
    {
        _accessState = Theme.Text("");
        _networkState = Theme.Text("");
        _channelNote = Theme.Text("");
        _version = Theme.Text("");

        ScrollViewer scroll = GlassDialogControls.Scroll();
        scroll.Content = _sections;
        Child = scroll;
        AttachScroll(scroll);

        BuildIdentity();
        _channel = BuildChannel();
        BuildMultiplayer(out _port, out _verbose);
        BuildAbout();

        TextBlock footer = Theme.Text("此页使用 Living Fork 原生设置组件承载；身份校验、发布通道、联机与版本能力均来自 PCL‑Plus 业务内核，界面不参与业务判定。");
        footer.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        footer.FontSize = 12;
        footer.TextWrapping = TextWrapping.Wrap;
        footer.Margin = new Thickness(4, 2, 4, 12);
        _sections.Children.Add(footer);

        Loaded += (_, _) => {
            PlusKernel.Current.AccessChanged += OnKernelChanged;
            PlusKernel.Current.ChannelChanged += OnKernelChanged;
            Reload();
        };
        Unloaded += (_, _) => {
            PlusKernel.Current.AccessChanged -= OnKernelChanged;
            PlusKernel.Current.ChannelChanged -= OnKernelChanged;
        };
    }

    private void BuildIdentity()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, "设备身份");

        var copy = GlassDialogControls.Button("复制");
        copy.VerticalAlignment = VerticalAlignment.Center;
        copy.Click += (_, _) => {
            try {
                Clipboard.SetText(PlusKernel.Current.Hwid.DeviceHwid);
                ModMain.Hint("设备标识已复制到剪贴板。", ModMain.HintType.Green);
            }
            catch (Exception error) {
                ModMain.Hint("复制设备标识失败：" + error.Message, ModMain.HintType.Red);
            }
        };
        var hwidBox = new TextBox {
            Text = PlusKernel.Current.Initialized ? PlusKernel.Current.Hwid.DeviceHwid : "尚未初始化",
            IsReadOnly = true, Style = Theme.Style("GlassPresentationTextBox"), Width = 348, FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
        };
        hwidBox.ToolTip = "原始 HWID，可完整复制后用于白名单登记。";
        AutomationProperties.SetName(hwidBox, "设备标识");
        GlassSettingRows.Row(group, "设备标识", "对外展示的是原始 HWID；校验时再以随机偏移生成衍生密文比对。",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { hwidBox, copy } });

        _accessState.FontSize = 13;
        _accessState.VerticalAlignment = VerticalAlignment.Center;
        var refresh = GlassDialogControls.Button("重新校验");
        refresh.VerticalAlignment = VerticalAlignment.Center;
        refresh.Click += (_, _) => {
            try { PlusKernel.Current.RefreshAccess(); }
            catch (Exception error) { ModMain.Hint("重新校验失败：" + error.Message, ModMain.HintType.Red); }
            Reload();
        };
        GlassSettingRows.Row(group, "校验状态", "白名单、内嵌 HWID 或协作者密钥任一项通过，即可进入高级通道。",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { _accessState, new Border { Width = 12 }, refresh } });

        var bind = GlassDialogControls.Button("绑定本机");
        bind.VerticalAlignment = VerticalAlignment.Center;
        bind.Click += (_, _) => {
            if (ModMain.MyMsgBox("将本机 HWID 以变换形式写入白名单？该操作只影响本机，可随时撤销或替换白名单文件。",
                "绑定设备", "绑定", "取消") != 1) return;
            try {
                ModMain.Hint(PlusKernel.Current.BindDevice(), ModMain.HintType.Green);
                PlusKernel.Current.RefreshAccess();
            }
            catch (Exception error) { ModMain.Hint("绑定设备失败：" + error.Message, ModMain.HintType.Red); }
            Reload();
        };
        GlassSettingRows.Row(group, "设备绑定", "把本机写入白名单，等同于由创作者授权这台设备。", bind);

        _key = new PasswordBox {
            Style = Theme.Style("GlassPresentationPasswordBox"), Width = 220,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetName(_key, "访问密钥");
        var apply = GlassDialogControls.Button("设定");
        apply.VerticalAlignment = VerticalAlignment.Center;
        apply.Click += (_, _) => {
            string key = _key.Password.Trim();
            if (key.Length == 0) {
                ModMain.Hint("请先输入访问密钥。", ModMain.HintType.Red);
                return;
            }
            if (ModMain.MyMsgBox("设定后只保存密钥哈希，不保存密钥原文。确定使用这枚密钥吗？",
                "设定访问密钥", "设定", "取消") != 1) return;
            try {
                ModMain.Hint(PlusKernel.Current.SetAccessKey(key), ModMain.HintType.Green);
                _key.Clear();
                PlusKernel.Current.RefreshAccess(key);
            }
            catch (Exception error) { ModMain.Hint("设定访问密钥失败：" + error.Message, ModMain.HintType.Red); }
            Reload();
        };
        var clear = GlassDialogControls.Button("清除");
        clear.VerticalAlignment = VerticalAlignment.Center;
        clear.Margin = new Thickness(8, 0, 0, 0);
        clear.Click += (_, _) => {
            if (ModMain.MyMsgBox("要清除本机保存的访问密钥哈希吗？清除后将回到未授权状态。",
                "清除访问密钥", "清除", "取消", IsWarn: true) != 1) return;
            try {
                ModMain.Hint(PlusKernel.Current.ClearAccessKey(), ModMain.HintType.Green);
                PlusKernel.Current.RefreshAccess();
            }
            catch (Exception error) { ModMain.Hint("清除访问密钥失败：" + error.Message, ModMain.HintType.Red); }
            Reload();
        };
        GlassSettingRows.Row(group, "访问密钥", "协作者密钥只用于本机校验；偏移量与密钥都不会写入日志。",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { _key, apply, clear } });
    }

    private ComboBox BuildChannel()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, "发布通道");
        var channel = new ComboBox {
            Style = Theme.Style("GlassPresentationComboBox"), Width = 220,
            VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { "稳定版", "Beta 通道", "BF 高级通道" }
        };
        channel.DropDownOpened += (_, _) => {
            if (channel.ItemContainerGenerator.ContainerFromIndex((int)LauncherChannel.Bf) is ComboBoxItem advanced) {
                advanced.IsEnabled = PlusKernel.Current.Advanced;
                advanced.ToolTip = PlusKernel.Current.Advanced ? null : "未通过高级通道校验，暂不可用。";
            }
        };
        channel.SelectionChanged += (_, _) => {
            if (_reading || channel.SelectedIndex < 0) return;
            if (!PlusKernel.Current.TrySetChannel((LauncherChannel)channel.SelectedIndex, out string message)) {
                ModMain.Hint(message, ModMain.HintType.Red);
                Reload();
                return;
            }
            // 通道只保留一份来源：Plus 页决定后同步到启动器原生更新通道，避免两处设置互相覆盖。
            ModLauncherUpdate.ChangeUpdateChannel(
                channel.SelectedIndex == (int)LauncherChannel.Stable ? 0 : 1, () => true);
            ModMain.Hint(message, ModMain.HintType.Green);
            Reload();
        };
        GlassSettingRow row = GlassSettingRows.Row(group, "接收通道", "稳定版与 Beta 通道始终可用；BF 高级通道需要先通过设备或密钥校验。", channel);
        _channelNote.FontSize = 12;
        _channelNote.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        _channelNote.TextWrapping = TextWrapping.Wrap;
        _channelNote.Margin = new Thickness(0, 8, 0, 0);
        row.AddBelow(_channelNote);
        return channel;
    }

    private void BuildMultiplayer(out TextBox port, out CheckBox verbose)
    {
        GlassSettingRowStack network = GlassSettingRows.Group(_sections, "联机与网络");
        _networkState.FontSize = 13;
        _networkState.TextWrapping = TextWrapping.Wrap;
        _networkState.VerticalAlignment = VerticalAlignment.Center;
        _networkState.MaxWidth = 300;
        var probe = GlassDialogControls.Button("重新检测");
        probe.VerticalAlignment = VerticalAlignment.Center;
        probe.Margin = new Thickness(8, 0, 0, 0);
        probe.Click += (_, _) => {
            try {
                PlusKernel.Current.Ipv6.RefreshAvailability();
                Reload();
            }
            catch (Exception error) { ModMain.Hint("检测 IPv6 网络失败：" + error.Message, ModMain.HintType.Red); }
        };
        GlassSettingRows.Row(network, "公网 IPv6", "IPv6 直连联机依赖公网 IPv6；没有公网地址时该方案不可用。",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { _networkState, probe } });

        var portBox = new TextBox { Style = Theme.Style("GlassPresentationTextBox"), Width = 86, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(portBox, "IPv6 直连端口");
        var save = GlassDialogControls.Button("应用");
        save.VerticalAlignment = VerticalAlignment.Center;
        save.Margin = new Thickness(8, 0, 0, 0);
        save.Click += (_, _) => {
            if (!int.TryParse(portBox.Text.Trim(), out int value) || value is < 1024 or > 65535) {
                ModMain.Hint("端口需为 1024 到 65535 之间的整数。", ModMain.HintType.Red);
                Reload();
                return;
            }
            PlusKernel.Current.Settings.SetInt(PlusSettingKeys.Ipv6Port, value);
            ModMain.Hint($"IPv6 直连端口已设为 {value}。", ModMain.HintType.Green);
            Reload();
        };
        GlassSettingRows.Row(network, "IPv6 直连端口", "主机监听端口；对方连接时需要填写同一个端口。",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { portBox, save } });
        port = portBox;

        GlassSettingRowStack diagnostics = GlassSettingRows.Group(_sections, "日志与诊断");
        var verboseSwitch = new CheckBox {
            Style = Theme.Style("GlassPresentationSwitch"), VerticalAlignment = VerticalAlignment.Center
        };
        verboseSwitch.Checked += (_, _) => ApplyVerbose(verboseSwitch);
        verboseSwitch.Unchecked += (_, _) => ApplyVerbose(verboseSwitch);
        GlassSettingRows.Row(diagnostics, "记录详细日志", "开启后记录更多内核诊断信息，仅写入本地日志，不影响正常使用。", verboseSwitch);
        verbose = verboseSwitch;
    }

    private void BuildAbout()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, "内核信息");
        _version.FontSize = 13;
        _version.VerticalAlignment = VerticalAlignment.Center;
        GlassSettingRows.Row(group, "PCL‑Plus 内核版本", "业务内核随启动器一同发布，界面层保持独立。", _version);

        var open = GlassDialogControls.Button("打开目录");
        open.VerticalAlignment = VerticalAlignment.Center;
        open.Click += (_, _) => {
            try { ModBase.OpenExplorer(PlusKernel.Current.DataDirectory); }
            catch (Exception error) { ModMain.Hint("打开数据目录失败：" + error.Message, ModMain.HintType.Red); }
        };
        GlassSettingRows.Row(group, "内核数据目录", "账号身份、版本记录与设置数据集中存放在这里。", open);
    }

    private void ApplyVerbose(CheckBox toggle)
    {
        if (_reading) return;
        bool enabled = toggle.IsChecked == true;
        PlusKernel.Current.Settings.SetBool(PlusSettingKeys.VerboseLog, enabled);
        PCLPlus.Core.Diagnostics.PlusLog.Verbose = enabled;
        ModMain.Hint(enabled ? "已开启详细日志。" : "已关闭详细日志。", ModMain.HintType.Green);
    }

    private void OnKernelChanged()
    {
        if (!Dispatcher.CheckAccess()) {
            Dispatcher.BeginInvoke(new Action(Reload));
            return;
        }
        Reload();
    }

    private void Reload()
    {
        _reading = true;
        try {
            PlusKernel kernel = PlusKernel.Current;
            if (!kernel.Initialized) {
                _accessState.Text = "内核尚未就绪";
                _networkState.Text = "尚未检测网络。";
                return;
            }
            _accessState.Text = kernel.Access.Passed
                ? $"已通过 · {kernel.Access.Source}"
                : $"未通过 · {kernel.Access.Source}";
            _networkState.Text = kernel.Ipv6.Availability.Detail;
            _port.Text = kernel.Settings.GetInt(PlusSettingKeys.Ipv6Port, 25566).ToString();
            _verbose.IsChecked = kernel.Settings.GetBool(PlusSettingKeys.VerboseLog);
            _version.Text = typeof(PlusKernel).Assembly.GetName().Version?.ToString() ?? "未知";

            _channel.SelectedIndex = (int)kernel.Channel;
            _channel.ToolTip = kernel.Advanced ? null : "BF 高级通道需要先通过设备或密钥校验。";
            _channelNote.Text = kernel.Advanced
                ? "本机已通过高级通道校验，可在三个通道之间自由切换。"
                : "本机未通过高级通道校验，只能在 Beta 与稳定版之间切换。";
        }
        catch (Exception error) {
            PCLPlus.Core.Diagnostics.PlusLog.Warning("设置页", "刷新 Plus 设置页失败：" + error.Message);
        }
        finally { _reading = false; }
    }
}
