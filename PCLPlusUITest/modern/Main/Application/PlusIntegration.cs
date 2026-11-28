// SPDX-License-Identifier: MPL-2.0
// PCL‑Plus 业务内核在 Living Fork 宿主中的唯一入口：只做生命周期初始化和日志转发。
#nullable enable
using System;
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
            PlusKernel.Current.Initialize(null, ModBase.VersionBaseName, null, new LauncherVersionInstaller());
            PlusLog.Emitted += Forward;
            // 启动器原生通道是唯一持久化来源；首次启动时把它换算成内核通道，避免两套通道各说各话。
            if (ModLauncherUpdate.PreferredUpdateChannel() == ModLauncherUpdate.UpdateChannel.Stable)
                PlusKernel.Current.TrySetChannel(LauncherChannel.Stable, out _);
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
