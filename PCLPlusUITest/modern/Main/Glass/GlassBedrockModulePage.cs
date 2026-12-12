// SPDX-License-Identifier: MPL-2.0
// PCL_Plus · 基岩版插拔模块页面。复用 Plus 的检测与启动服务，不改变 Java 主干。
#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using MeloongCore.Wpf;
using PCLPlus.Core.Modules.Bedrock;

namespace PCL;

public sealed class GlassBedrockModulePage : GlassWorkspacePage
{
    private readonly StackPanel _sections = new() { Margin = new Thickness(25, 16, 25, 20) };
    private readonly StackPanel _installs = new();
    private readonly StackPanel _customPaths = new();
    private readonly TextBlock _status;

    internal GlassBedrockModulePage()
    {
        _status = Theme.Text("");
        _status.TextWrapping = TextWrapping.Wrap;

        ScrollViewer scroll = GlassDialogControls.Scroll();
        scroll.Content = _sections;
        Child = scroll;
        AttachScroll(scroll);

        Build();
        Loaded += (_, _) => Reload();
    }

    private void Build()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, "基岩版");
        GlassSettingRows.Row(group, "模块状态", "独立插拔模块：检测系统里已安装的基岩版（微软商店版或 GDK 便携版）并直接启动，不影响 Java 版本、下载与启动流程。", _status);

        var refresh = GlassDialogControls.Button("刷新检测");
        refresh.Click += (_, _) => Reload();
        var stop = GlassDialogControls.Button("停止全部");
        stop.Click += (_, _) => {
            int count = BedrockService.StopAll();
            ModMain.Hint(count == 0 ? "没有正在运行的基岩版进程。" : $"已停止 {count} 个基岩版进程。");
            Reload();
        };
        var saves = GlassDialogControls.Button("打开存档目录");
        saves.Click += (_, _) => {
            try { ModBase.OpenExplorer(BedrockService.GetSavesDirectory()); }
            catch (Exception error) { ModMain.Hint("打开基岩版存档目录失败：" + error.Message, ModMain.HintType.Red); }
        };
        var addPath = GlassDialogControls.Button("添加自定义路径");
        addPath.Click += (_, _) => AddCustomPath();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(refresh);
        actions.Children.Add(stop);
        actions.Children.Add(saves);
        actions.Children.Add(addPath);
        GlassSettingRows.Row(group, "操作", "停止按钮只会结束基岩版进程，不影响 Java 游戏。", actions);

        GlassSettingRowStack custom = GlassSettingRows.Group(_sections, "自定义路径");
        _customPaths.Margin = new Thickness(0, 0, 0, 6);
        GlassSettingRows.Row(custom, "GDK 便携版目录", "手动添加解包后的 GDK 目录；启动器会扫描该目录及其一级子目录中的 Minecraft.Windows.exe，不会复制或修改游戏文件。", _customPaths, wide: true);

        GlassSettingRowStack list = GlassSettingRows.Group(_sections, "已安装的基岩版");
        _installs.Margin = new Thickness(0, 0, 0, 6);
        GlassSettingRows.Row(list, "安装列表", "微软商店版与 GDK 便携版都会出现在这里；未安装时请先在 Microsoft Store 安装。", _installs, wide: true);

        TextBlock footer = Theme.Text("基岩版使用独立进程与存档；本模块不修改任何 Java 实例，也不会把基岩版文件混入 Java 版本目录。");
        footer.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        footer.FontSize = 12;
        footer.TextWrapping = TextWrapping.Wrap;
        footer.Margin = new Thickness(4, 2, 4, 12);
        _sections.Children.Add(footer);
    }

    private void Reload()
    {
        var customPaths = BedrockCustomPaths.Load();
        var installs = BedrockService.Detect(customPaths, out string? error);
        _status.Text = string.IsNullOrWhiteSpace(error)
            ? (installs.Count == 0
                ? "未检测到已安装的基岩版。"
                : $"已检测到 {installs.Count} 个基岩版安装" +
                  (customPaths.Count == 0 ? "。" : $"，其中包含 {customPaths.Count} 条自定义路径。"))
            : "检测失败：" + error;

        RebuildCustomPaths(customPaths);
        _installs.Children.Clear();
        if (installs.Count == 0)
        {
            TextBlock empty = Theme.Text("尚未发现可启动的基岩版。请先在 Microsoft Store 安装，或把 GDK 便携版目录加入扫描。");
            empty.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            empty.FontSize = 12.5;
            empty.TextWrapping = TextWrapping.Wrap;
            empty.Margin = new Thickness(0, 6, 0, 6);
            _installs.Children.Add(empty);
            return;
        }

        foreach (BedrockInstall install in installs)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
            var launch = GlassDialogControls.Button("启动");
            launch.MinWidth = 86;
            launch.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(launch, Dock.Right);
            launch.Click += (_, _) => Launch(install);
            row.Children.Add(launch);

            var text = new StackPanel();
            TextBlock name = Theme.Text(install.DisplayName + (string.IsNullOrWhiteSpace(install.Version) ? "" : " · " + install.Version));
            name.FontSize = 13;
            TextBlock detail = Theme.Text(install.Kind == BedrockKind.Store ? "微软商店版 · " + (install.PackageFamilyName ?? "") : "GDK 便携版 · " + (install.ExecutablePath ?? ""));
            detail.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            detail.FontSize = 11.5;
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(name);
            text.Children.Add(detail);
            row.Children.Add(text);

            _installs.Children.Add(row);
        }
    }

    private void AddCustomPath()
    {
        List<string> selected;
        try
        {
            selected = Dialogs.SelectFolder("选择基岩版 GDK 便携版目录", false);
        }
        catch (Exception ex)
        {
            ModMain.Hint("打开目录选择器失败：" + ex.Message, ModMain.HintType.Red);
            return;
        }

        if (selected.Count == 0) return;
        if (!BedrockCustomPaths.Add(selected[0], out string? error))
        {
            ModMain.Hint(error ?? "添加自定义路径失败。", ModMain.HintType.Red);
            return;
        }

        Reload();
        ModMain.Hint("已添加基岩版自定义路径。", ModMain.HintType.Green);
    }

    private void RemoveCustomPath(string path)
    {
        if (!BedrockCustomPaths.Remove(path, out string? error))
        {
            ModMain.Hint(error ?? "移除自定义路径失败。", ModMain.HintType.Red);
            return;
        }

        Reload();
        ModMain.Hint("已移除基岩版自定义路径。", ModMain.HintType.Green);
    }

    private void RebuildCustomPaths(IReadOnlyList<string> paths)
    {
        _customPaths.Children.Clear();
        if (paths.Count == 0)
        {
            TextBlock empty = Theme.Text("尚未添加自定义路径。点“添加自定义路径”选择解包后的 GDK 目录。");
            empty.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            empty.FontSize = 12.5;
            empty.TextWrapping = TextWrapping.Wrap;
            empty.Margin = new Thickness(0, 6, 0, 6);
            _customPaths.Children.Add(empty);
            return;
        }

        foreach (string path in paths)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
            var remove = GlassDialogControls.Button("移除");
            remove.MinWidth = 68;
            remove.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(remove, Dock.Right);
            remove.Click += (_, _) => RemoveCustomPath(path);
            row.Children.Add(remove);

            TextBlock text = Theme.Text(path);
            text.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            text.FontSize = 11.5;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.ToolTip = path;
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);

            _customPaths.Children.Add(row);
        }
    }

    private void Launch(BedrockInstall install)
    {
        if (BedrockService.Launch(install, out string? error)) ModMain.Hint("已启动基岩版。", ModMain.HintType.Green);
        else ModMain.Hint("启动基岩版失败：" + (error ?? "未知错误"), ModMain.HintType.Red);
    }
}
