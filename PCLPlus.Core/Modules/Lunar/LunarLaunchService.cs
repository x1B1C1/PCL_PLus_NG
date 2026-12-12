// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Plus contributors.
#nullable enable
using System.Diagnostics;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Modules.Lunar;

/// <summary>Lunar Client 启动链路阶段。Lunar 自己负责账号、下载和 IPC，这里只跟踪进程生命周期。</summary>
public enum LunarLaunchPhase
{
    Idle,
    Launching,
    Running,
    Stopped,
    Failed
}

/// <summary>一次 Lunar 启动/退出状态快照，供 UI 和刷新调度共同消费。</summary>
public sealed record LunarLaunchStatus(
    LunarLaunchPhase Phase,
    LunarInstall? Install,
    string Message,
    int? ProcessId)
{
    public static LunarLaunchStatus Idle { get; } = new(LunarLaunchPhase.Idle, null, "尚未启动 Lunar Client。", null);
}

/// <summary>
/// Lunar Client 的进程生命周期服务。
/// 只暴露真实发生的状态变化，不创建轮询定时器：启动时、启动失败时、进程退出时各发一次事件。
/// </summary>
public static class LunarLaunchService
{
    private static readonly object Gate = new();
    private static LunarLaunchStatus _current = LunarLaunchStatus.Idle;

    public static LunarLaunchStatus Current
    {
        get
        {
            lock (Gate) return _current;
        }
    }

    /// <summary>在 UI 线程之外也可能触发；订阅方自行切回自己的 Dispatcher。</summary>
    public static event EventHandler<LunarLaunchStatus>? StatusChanged;

    public static bool Launch(LunarInstall install, out string message)
    {
        ArgumentNullException.ThrowIfNull(install);

        if (!File.Exists(install.ExecutablePath))
        {
            message = "Lunar Client 可执行文件不存在，请重新检测或重新安装。";
            Publish(new LunarLaunchStatus(LunarLaunchPhase.Failed, install, message, null));
            return false;
        }

        LunarLaunchStatus previous = Current;
        if (previous.Phase is LunarLaunchPhase.Launching or LunarLaunchPhase.Running
            && previous.Install is { } running
            && string.Equals(running.ExecutablePath, install.ExecutablePath, StringComparison.OrdinalIgnoreCase))
        {
            message = "Lunar Client 已经在启动或运行中。";
            return false;
        }

        Publish(new LunarLaunchStatus(LunarLaunchPhase.Launching, install, "正在启动 Lunar Client……", null));

        try
        {
            Process? process = LunarClientLocator.Start(install, out message, out string? error);
            if (process is null)
            {
                string failure = string.IsNullOrWhiteSpace(message) ? error ?? "启动 Lunar Client 失败。" : message;
                Publish(new LunarLaunchStatus(LunarLaunchPhase.Failed, install, failure, null));
                return false;
            }

            int pid = process.Id;
            int stopped = 0;
            void StopProcess()
            {
                if (Interlocked.Exchange(ref stopped, 1) != 0) return;
                LunarClientLocator.Release(process);
                Publish(new LunarLaunchStatus(
                    LunarLaunchPhase.Stopped,
                    install,
                    "Lunar Client 已退出。",
                    pid));
            }

            process.Exited += (_, _) => StopProcess();
            process.EnableRaisingEvents = true;

            // 进程可能在注册 Exited 之前就退出；HasExited 是这条竞态的兜底。
            if (process.HasExited)
            {
                StopProcess();
                message = "Lunar Client 已退出。";
                return true;
            }

            Publish(new LunarLaunchStatus(LunarLaunchPhase.Running, install, "Lunar Client 正在运行。", pid));
            message = "已启动 Lunar Client。";
            PlusLog.Success("模块", "已启动 Lunar Client。");
            return true;
        }
        catch (Exception error)
        {
            string failure = "启动 Lunar Client 失败：" + error.Message;
            Publish(new LunarLaunchStatus(LunarLaunchPhase.Failed, install, failure, null));
            PlusLog.Warning("模块", failure);
            message = failure;
            return false;
        }
    }

    private static void Publish(LunarLaunchStatus status)
    {
        lock (Gate) _current = status;

        EventHandler<LunarLaunchStatus>? handler = StatusChanged;
        if (handler is null) return;

        foreach (EventHandler<LunarLaunchStatus> callback in handler.GetInvocationList())
        {
            try
            {
                callback(null, status);
            }
            catch (Exception error)
            {
                // 订阅方的 UI 回调失败不能影响启动链路或其它订阅方。
                PlusLog.Warning("模块", "Lunar 启动状态回调失败：" + error.Message);
            }
        }
    }
}
