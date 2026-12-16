// SPDX-License-Identifier: MPL-2.0
// PCL_Plus · Lunar Client 插拔模块页面。界面只做检测与启动，不接管账号/IPC。
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCLPlus.Core.Modules.Lunar;

namespace PCL;

public sealed class GlassLunarModulePage : GlassWorkspacePage
{
    private readonly StackPanel _sections = new() { Margin = new Thickness(25, 16, 25, 20) };
    private readonly StackPanel _installs = new();
    private readonly List<Button> _installLaunchButtons = new();
    private readonly TextBlock _status;
    private readonly TextBlock _launchStatus;
    private readonly Border _launchDot;
    private readonly ProgressBar _launchProgress;
    private readonly Button _launch;
    private int _installCount;
    private bool _subscribed;
    private bool _loaded;
    private int _reloadVersion;
    private CancellationTokenSource? _reloadCts;

    internal GlassLunarModulePage()
    {
        _status = Theme.Text("");
        _status.TextWrapping = TextWrapping.Wrap;

        _launch = GlassDialogControls.Button("启动 Lunar Client");
        _launch.MinWidth = 150;
        _launch.IsEnabled = false;
        _launch.Click += (_, _) => LaunchFirst();

        _launchStatus = Theme.Text("尚未启动 Lunar Client。");
        _launchStatus.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        _launchStatus.FontSize = 12.5;
        _launchStatus.TextWrapping = TextWrapping.Wrap;
        _launchStatus.VerticalAlignment = VerticalAlignment.Center;

        _launchDot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Gray
        };

        _launchProgress = new ProgressBar
        {
            IsIndeterminate = true,
            Height = 3,
            Width = 190,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed
        };

        ScrollViewer scroll = GlassDialogControls.Scroll();
        scroll.Content = _sections;
        Child = scroll;
        AttachScroll(scroll);

        Build();
        ApplyLaunchStatus(LunarLaunchService.Current);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _loaded = true;
        if (!_subscribed)
        {
            LunarLaunchService.StatusChanged += OnLaunchStatusChanged;
            _subscribed = true;
        }
        _ = ReloadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _loaded = false;
        _reloadCts?.Cancel();
        if (_subscribed)
        {
            LunarLaunchService.StatusChanged -= OnLaunchStatusChanged;
            _subscribed = false;
        }
    }

    private void Build()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, "Lunar Client");
        GlassSettingRows.Row(group, "模块状态", "独立插拔模块：只检测并启动本机 Lunar Client，不接管它的账号、安装器和 IPC，因此不会影响 Java 版本与启动主干。", _status);

        var launchBox = new StackPanel();
        launchBox.Children.Add(_launch);
        var statusLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        statusLine.Children.Add(_launchDot);
        statusLine.Children.Add(_launchStatus);
        launchBox.Children.Add(statusLine);
        launchBox.Children.Add(_launchProgress);
        GlassSettingRows.Row(group, "启动", "启动后只跟踪 Lunar Client 进程；启动中、运行中、已退出都会即时更新，不依赖定时器轮询。", launchBox);

        var refresh = GlassDialogControls.Button("刷新检测");
        refresh.Click += (_, _) => _ = ReloadAsync();
        var website = GlassDialogControls.Button("打开官网");
        website.Click += (_, _) => LunarClientLocator.OpenWebsite();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(refresh);
        actions.Children.Add(website);
        GlassSettingRows.Row(group, "安装与官网", "没有检测到安装时，可以从官网下载安装后回到这里刷新。", actions);

        GlassSettingRowStack list = GlassSettingRows.Group(_sections, "已检测到的安装");
        _installs.Margin = new Thickness(0, 0, 0, 6);
        GlassSettingRows.Row(list, "安装列表", "同一台机器存在多个 Lunar Client 时，这里会全部列出。", _installs, wide: true);

        TextBlock footer = Theme.Text("Lunar Client 是独立第三方客户端，本模块仅负责发现、启动与进程生命周期跟踪；账号与游戏文件均由 Lunar Client 自己管理。");
        footer.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        footer.FontSize = 12;
        footer.TextWrapping = TextWrapping.Wrap;
        footer.Margin = new Thickness(4, 2, 4, 12);
        _sections.Children.Add(footer);
    }

    private async Task ReloadAsync()
    {
        if (!_loaded) return;

        int version = ++_reloadVersion;
        _reloadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _reloadCts = cts;
        _status.Text = "正在检测 Lunar Client……";

        try
        {
            IReadOnlyList<LunarInstall> installs = await Task.Run(() => LunarClientLocator.Find(cts.Token), cts.Token);
            if (!_loaded || cts.IsCancellationRequested || version != _reloadVersion) return;
            ApplyInstalls(installs);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (_loaded && version == _reloadVersion) _status.Text = "检测 Lunar Client 失败：" + error.Message;
        }
        finally
        {
            if (ReferenceEquals(_reloadCts, cts)) _reloadCts = null;
            cts.Dispose();
        }
    }

    private void ApplyInstalls(IReadOnlyList<LunarInstall> installs)
    {
        _installCount = installs.Count;
        _status.Text = installs.Count == 0
            ? "未检测到 Lunar Client。可以从官网安装后再刷新检测。"
            : $"已检测到 {installs.Count} 个 Lunar Client 安装。";
        _launch.Tag = installs.Count == 0 ? null : installs[0];

        _installs.Children.Clear();
        _installLaunchButtons.Clear();
        if (installs.Count == 0)
        {
            TextBlock empty = Theme.Text("尚未发现可用的 Lunar Client。");
            empty.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            empty.FontSize = 12.5;
            empty.Margin = new Thickness(0, 6, 0, 6);
            _installs.Children.Add(empty);
            ApplyLaunchStatus(LunarLaunchService.Current);
            return;
        }

        foreach (LunarInstall install in installs)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
            var launch = GlassDialogControls.Button("启动");
            launch.MinWidth = 86;
            launch.HorizontalAlignment = HorizontalAlignment.Right;
            launch.Tag = install;
            DockPanel.SetDock(launch, Dock.Right);
            launch.Click += (_, _) => Launch(launch.Tag as LunarInstall);
            row.Children.Add(launch);
            _installLaunchButtons.Add(launch);

            var text = new StackPanel();
            TextBlock name = Theme.Text(install.DisplayName);
            name.FontSize = 13;
            TextBlock path = Theme.Text(install.ExecutablePath);
            path.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            path.FontSize = 11.5;
            path.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(name);
            text.Children.Add(path);
            row.Children.Add(text);

            _installs.Children.Add(row);
        }

        ApplyLaunchStatus(LunarLaunchService.Current);
    }

    private void LaunchFirst() => Launch(_launch.Tag as LunarInstall);

    private void Launch(LunarInstall? install)
    {
        if (install is null) return;
        if (!LunarLaunchService.Launch(install, out string message))
        {
            ApplyLaunchStatus(LunarLaunchService.Current);
            ModMain.Hint(message, ModMain.HintType.Red);
            return;
        }

        ApplyLaunchStatus(LunarLaunchService.Current);
    }

    private void OnLaunchStatusChanged(object? sender, LunarLaunchStatus status)
    {
        // Process.Exited 在线程池线程触发；页面只能在自己的 Dispatcher 上改控件。
        Dispatcher.BeginInvoke(new Action(() => ApplyLaunchStatus(status)));
    }

    private void ApplyLaunchStatus(LunarLaunchStatus status)
    {
        LunarLaunchPhase phase = status.Phase;
        _launchStatus.Text = string.IsNullOrWhiteSpace(status.Message) ? "尚未启动 Lunar Client。" : status.Message;
        _launchProgress.Visibility = phase == LunarLaunchPhase.Launching ? Visibility.Visible : Visibility.Collapsed;

        _launchDot.Background = phase switch
        {
            LunarLaunchPhase.Launching => new SolidColorBrush(Color.FromRgb(0xF2, 0xB1, 0x4C)),
            LunarLaunchPhase.Running => new SolidColorBrush(Color.FromRgb(0x4C, 0xC3, 0x8A)),
            LunarLaunchPhase.Failed => new SolidColorBrush(Color.FromRgb(0xE0, 0x5A, 0x5A)),
            LunarLaunchPhase.Stopped => new SolidColorBrush(Color.FromRgb(0x9A, 0xA6, 0xB8)),
            _ => new SolidColorBrush(Color.FromRgb(0x9A, 0xA6, 0xB8))
        };

        bool busy = phase is LunarLaunchPhase.Launching or LunarLaunchPhase.Running;
        _launch.IsEnabled = _installCount > 0 && !busy;
        foreach (Button button in _installLaunchButtons) button.IsEnabled = !busy;
    }
}
