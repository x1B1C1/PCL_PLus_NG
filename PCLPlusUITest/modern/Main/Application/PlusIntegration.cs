// SPDX-License-Identifier: MPL-2.0
// PCL‑Plus 业务内核在 Living Fork 宿主中的唯一入口：只做生命周期初始化和日志转发。
#nullable enable
using System;
using System.Linq;
using System.Windows;
using PCLPlus.Core.Diagnostics;
using PCLPlus.Core.Hosting;
using PCLPlus.Core.Update;

namespace PCL;

internal static class PlusIntegration
{
    private static bool _initialized;

    /// <summary>由启动流程调用一次；失败只记录日志，不阻断启动器。</summary>
    internal static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        try {
            // 界面语言在窗口创建前应用，避免首屏先显示中文再闪切。
            Lang.Apply(Settings.Get<string>("UiLanguage"));
            PlusLog.Emitted += Forward;
            PlusKernel.Current.Initialize(null, ModBase.VersionBaseName, null, new LauncherVersionInstaller());
            // 内核分支与原生更新通道保持一致：Beta / LF 分支接收预发布构建，稳定分支只接收正式版。
            ModLauncherUpdate.ChangeUpdateChannel(
                PlusKernel.Current.Channel == LauncherChannel.Stable ? 0 : 1, () => true);
            ModLauncherUpdate.PreferLfManifest = PlusKernel.Current.Channel == LauncherChannel.Lf;
            if (PlusKernel.Current.Sandboxed) {
                Logger.Warn("DS 沙箱环境检测：" + PlusKernel.Current.Sandbox?.Detail, LogBehavior.None);
                if (!Environment.GetCommandLineArgs().Contains("--test", StringComparer.Ordinal)) {
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => ModMain.MyMsgBox(
                        SandboxStatus.RestrictedMessage, "DS 沙箱环境", "确定", IsWarn: true)));
                }
            }
            Logger.Info("PCL‑Plus 业务内核已接入 Living Fork 宿主。", LogBehavior.None);
        }
        catch (Exception error) {
            Logger.Warn(error, "PCL‑Plus 业务内核初始化失败，相关功能暂不可用");
        }
    }

    private static void Forward(PlusLogEntry entry)
    {
        switch (entry.Level) {
            case PlusLogLevel.Error:
                Logger.Error(entry.Message, LogBehavior.None);
                break;
            case PlusLogLevel.Warning:
                Logger.Warn(entry.Message, LogBehavior.None);
                break;
            default:
                Logger.Info(entry.Message, LogBehavior.None);
                break;
        }
    }
}
