// SPDX-License-Identifier: MPL-2.0
// PCL Plus · Lunar Client 插拔模块页面。界面只做检测与启动，不接管账号/IPC。
#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using PCLPlus.Core.Modules.Lunar;

namespace PCL;

public sealed class GlassLunarModulePage : GlassWorkspacePage
{
    private readonly StackPanel _sections = new() { Margin = new Thickness(25, 16, 25, 20) };
    private readonly StackPanel _installs = new();
    private readonly TextBlock _status;
    private readonly Button _launch;

    internal GlassLunarModulePage()
    {
        _status = Theme.Text("");
        _status.TextWrapping = TextWrapping.Wrap;
        _launch = GlassDialogControls.Button("启动 Lunar Client");
        _launch.MinWidth = 150;
        _launch.IsEnabled = false;
        _launch.Click += (_, _) => LaunchFirst();

        ScrollViewer scroll = GlassDialogControls.Scroll();
        scroll.Content = _sections;
        Child = scroll;
        AttachScroll(scroll);

        Build();
        Loaded += (_, _) => Reload();
    }

    private void Build()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, "Lunar Client");
        GlassSettingRows.Row(group, "模块状态", "独立插拔模块：只检测并启动本机 Lunar Client，不接管它的账号、安装器和 IPC，因此不会影响 Java 版本与启动主干。", _status);
        GlassSettingRows.Row(group, "启动", "从已检测到的安装中启动 Lunar Client。", _launch);

        var refresh = GlassDialogControls.Button("刷新检测");
        refresh.Click += (_, _) => Reload();
        var website = GlassDialogControls.Button("打开官网");
        website.Click += (_, _) => LunarClientLocator.OpenWebsite();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(refresh);
        actions.Children.Add(website);
        GlassSettingRows.Row(group, "安装与官网", "没有检测到安装时，可以从官网下载安装后回到这里刷新。", actions);

        GlassSettingRowStack list = GlassSettingRows.Group(_sections, "已检测到的安装");
        _installs.Margin = new Thickness(0, 0, 0, 6);
        GlassSettingRows.Row(list, "安装列表", "同一台机器存在多个 Lunar Client 时，这里会全部列出。", _installs, wide: true);

        TextBlock footer = Theme.Text("Lunar Client 是独立第三方客户端，本模块仅负责发现与启动；账号与游戏文件均由 Lunar Client 自己管理。");
        footer.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        footer.FontSize = 12;
        footer.TextWrapping = TextWrapping.Wrap;
        footer.Margin = new Thickness(4, 2, 4, 12);
        _sections.Children.Add(footer);
    }

    private void Reload()
    {
        var installs = LunarClientLocator.Find();
        _status.Text = installs.Count == 0
            ? "未检测到 Lunar Client。可以从官网安装后再刷新检测。"
            : $"已检测到 {installs.Count} 个 Lunar Client 安装。";
        _launch.IsEnabled = installs.Count > 0;
        _launch.Tag = installs.FirstOrDefault();

        _installs.Children.Clear();
        if (installs.Count == 0)
        {
            TextBlock empty = Theme.Text("尚未发现可用的 Lunar Client。");
            empty.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            empty.FontSize = 12.5;
            empty.Margin = new Thickness(0, 6, 0, 6);
            _installs.Children.Add(empty);
            return;
        }

        foreach (LunarInstall install in installs)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
            var launch = GlassDialogControls.Button("启动");
            launch.MinWidth = 86;
            launch.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(launch, Dock.Right);
            launch.Click += (_, _) => Launch(install);
            row.Children.Add(launch);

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
    }

    private void LaunchFirst() => Launch(_launch.Tag as LunarInstall);

    private void Launch(LunarInstall? install)
    {
        if (install is null) return;
        LunarClientLocator.Launch(install, out string message);
        ModMain.Hint(message, ModMain.HintType.Green);
    }
}
