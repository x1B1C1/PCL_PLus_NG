// SPDX-License-Identifier: MPL-2.0
// PCL_Plus 业务设置页：由 PCL Living Fork 的原生设置组件承载，只包含 Plus 内核业务项。
#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using PCLPlus.Core.Hosting;
using PCLPlus.Core.Settings;

namespace PCL;

public sealed class PagePlusSettings : GlassWorkspacePage
{
    private readonly StackPanel _sections = new() { Margin = new Thickness(25, 16, 25, 20) };
    private readonly TextBlock _version;
    private CheckBox _verbose = null!;
    private ComboBox _language = null!;
    private bool _reading;

    internal PagePlusSettings()
    {
        _version = Theme.Text("");

        ScrollViewer scroll = GlassDialogControls.Scroll();
        scroll.Content = _sections;
        Child = scroll;
        AttachScroll(scroll);

        BuildLanguage();
        BuildDiagnostics(out _verbose);
        BuildAbout();

        TextBlock footer = Theme.Text(Lang.Text("Plus.Footer",
            "此页使用 Living Fork 原生设置组件承载。联机网络设置已移至联机页，发布分支由更新页直接选择。"));
        footer.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        footer.FontSize = 12;
        footer.TextWrapping = TextWrapping.Wrap;
        footer.Margin = new Thickness(4, 2, 4, 12);
        _sections.Children.Add(footer);

        Loaded += (_, _) => {
            PlusKernel.Current.ChannelChanged += OnKernelChanged;
            Reload();
        };
        Unloaded += (_, _) => PlusKernel.Current.ChannelChanged -= OnKernelChanged;
    }

    private void BuildLanguage()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, Lang.Text("Plus.Interface", "界面"));
        var language = new ComboBox {
            Style = Theme.Style("GlassPresentationComboBox"), Width = 180, VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { "简体中文", "English" }
        };
        language.SelectedIndex = Lang.Culture.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        language.SelectionChanged += (_, _) => ChangeLanguage(language);
        _language = language;
        GlassSettingRows.Row(group, Lang.Text("Plus.Language", "界面语言"),
            Lang.Text("Plus.Language.Hint", "选择界面显示语言，切换后立即应用到导航与设置页。"), language);
    }

    private void ChangeLanguage(ComboBox language)
    {
        if (_reading || language.SelectedIndex < 0) return;
        string code = language.SelectedIndex == 1 ? "en-US" : "zh-CN";
        Settings.Set("UiLanguage", code);
        Lang.Apply(code);
        ModMain.FrmMain?.GlassView?.ApplyLanguage();
        ModMain.Hint(Lang.Text("Plus.Language.Changed", "界面语言已切换。"), ModMain.HintType.Green);
        // Rebuild the current workspace so the sidebar and this page pick the new strings up immediately.
        Dispatcher.BeginInvoke(new Action(() => {
            ModMain.FrmSetupPlus = null!;
            ModMain.FrmMain?.PageChange(FormMain.PageType.Setup, FormMain.PageSubType.SetupPlus);
        }));
    }

    private void BuildDiagnostics(out CheckBox verbose)
    {
        GlassSettingRowStack diagnostics = GlassSettingRows.Group(_sections, Lang.Text("Plus.Diagnostics", "日志与诊断"));
        var verboseSwitch = new CheckBox {
            Style = Theme.Style("GlassPresentationSwitch"), VerticalAlignment = VerticalAlignment.Center
        };
        verboseSwitch.Checked += (_, _) => ApplyVerbose(verboseSwitch);
        verboseSwitch.Unchecked += (_, _) => ApplyVerbose(verboseSwitch);
        GlassSettingRows.Row(diagnostics, Lang.Text("Plus.Verbose", "记录详细日志"),
            Lang.Text("Plus.Verbose.Hint", "开启后记录更多内核诊断信息，仅写入本地日志，不影响正常使用。"), verboseSwitch);
        verbose = verboseSwitch;
    }

    private void BuildAbout()
    {
        GlassSettingRowStack group = GlassSettingRows.Group(_sections, Lang.Text("Plus.Kernel", "内核信息"));
        _version.FontSize = 13;
        _version.VerticalAlignment = VerticalAlignment.Center;
        GlassSettingRows.Row(group, Lang.Text("Plus.KernelVersion", "PCL_Plus 内核版本"),
            Lang.Text("Plus.KernelVersion.Hint", "业务内核随启动器一同发布，界面层保持独立。"), _version);

        var open = GlassDialogControls.Button(Lang.Text("Plus.OpenDirectory", "打开目录"));
        open.VerticalAlignment = VerticalAlignment.Center;
        open.Click += (_, _) => {
            try { ModBase.OpenExplorer(PlusKernel.Current.DataDirectory); }
            catch (Exception error) { ModMain.Hint(Lang.Text("Plus.OpenFailed", "打开数据目录失败：") + error.Message, ModMain.HintType.Red); }
        };
        GlassSettingRows.Row(group, Lang.Text("Plus.DataDirectory", "内核数据目录"),
            Lang.Text("Plus.DataDirectory.Hint", "版本记录、联机设置与诊断日志集中存放在这里。"), open);
    }

    private void ApplyVerbose(CheckBox toggle)
    {
        if (_reading) return;
        bool enabled = toggle.IsChecked == true;
        PlusKernel.Current.Settings.SetBool(PlusSettingKeys.VerboseLog, enabled);
        PCLPlus.Core.Diagnostics.PlusLog.Verbose = enabled;
        ModMain.Hint(enabled
            ? Lang.Text("Plus.Verbose.On", "已开启详细日志。")
            : Lang.Text("Plus.Verbose.Off", "已关闭详细日志。"), ModMain.HintType.Green);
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
                _version.Text = Lang.Text("Plus.NotReady", "内核尚未就绪");
                return;
            }
            _verbose.IsChecked = kernel.Settings.GetBool(PlusSettingKeys.VerboseLog);
            _version.Text = typeof(PlusKernel).Assembly.GetName().Version?.ToString() ?? Lang.Text("Plus.Unknown", "未知");
        }
        catch (Exception error) {
            PCLPlus.Core.Diagnostics.PlusLog.Warning("设置页", "刷新 Plus 设置页失败：" + error.Message);
        }
        finally { _reading = false; }
    }
}

