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
    private static readonly object ProcessGate = new();
    private static LunarLaunchStatus _current = LunarLaunchStatus.Idle;
    private static long _nextGeneration;
    private static long _currentGeneration;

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

        if (!TryBeginLaunch(install, out long generation, out LunarLaunchStatus launchStatus, out bool missing))
        {
            if (missing)
            {
                Notify(launchStatus);
                message = launchStatus.Message;
            }
            else
            {
                message = "Lunar Client 已经在启动或运行中。";
            }
            return false;
        }

        Notify(launchStatus);

        int stopped = 0;
        int released = 0;
        int pid = 0;
        Process? process = null;
        void ReleaseOnce()
        {
            if (process is not null && Interlocked.Exchange(ref released, 1) == 0) LunarClientLocator.Release(process);
        }
        void StopProcess()
        {
            if (Interlocked.Exchange(ref stopped, 1) != 0) return;
            lock (ProcessGate)
            {
                ReleaseOnce();
                Publish(
                    new LunarLaunchStatus(LunarLaunchPhase.Stopped, install, "Lunar Client 已退出。", pid),
                    generation,
                    requireActive: true);
            }
        }
        async Task ObserveExitAsync()
        {
            try
            {
                await process!.WaitForExitAsync().ConfigureAwait(false);
            }
            catch
            {
                // 进程已被释放（通常是 StopProcess 先完成）时无需再次通知。
                return;
            }

            StopProcess();
        }

        try
        {
            process = LunarClientLocator.Start(install, out message, out string? error);
            if (process is null)
            {
                string failure = string.IsNullOrWhiteSpace(message) ? error ?? "启动 Lunar Client 失败。" : message;
                Publish(
                    new LunarLaunchStatus(LunarLaunchPhase.Failed, install, failure, null),
                    generation,
                    expectedPhase: LunarLaunchPhase.Launching);
                message = failure;
                return false;
            }

            pid = process.Id;
            process.Exited += (_, _) => StopProcess();

            // Exited 可能在线程池上同步触发 Release，必须和启动收尾在同一把锁下排序。
            lock (ProcessGate)
            {
                process.EnableRaisingEvents = true;

                // 进程可能在注册 Exited 之前就退出；HasExited 是这条竞态的兜底。
                if (process.HasExited)
                {
                    StopProcess();
                    message = "Lunar Client 已退出。";
                    return true;
                }

                if (!Publish(
                        new LunarLaunchStatus(LunarLaunchPhase.Running, install, "Lunar Client 正在运行。", pid),
                        generation,
                        expectedPhase: LunarLaunchPhase.Launching))
                {
                    ReleaseOnce();
                    message = "Lunar Client 已退出。";
                    return true;
                }

                // 进程也可能恰好在第一次 HasExited 之后、发布 Running 之前退出。
                // 此时再确认一次，避免短暂把已经退出的进程显示为运行中。
                if (process.HasExited)
                {
                    StopProcess();
                    message = "Lunar Client 已退出。";
                    return true;
                }

                // Exited 事件在极端情况下可能晚于进程结束到达；异步等待提供第二条退出通知路径。
                _ = ObserveExitAsync();
            }

            message = "已启动 Lunar Client。";
            try
            {
                PlusLog.Success("模块", "已启动 Lunar Client。");
            }
            catch
            {
                // 日志失败不能把已经启动的进程改写成失败状态。
            }
            return true;
        }
        catch (Exception error)
        {
            string failure = "启动 Lunar Client 失败：" + error.Message;
            if (process is not null)
            {
                if (Volatile.Read(ref stopped) != 0)
                {
                    message = "Lunar Client 已退出。";
                    return true;
                }

                lock (ProcessGate)
                {
                    if (stopped != 0)
                    {
                        message = "Lunar Client 已退出。";
                        return true;
                    }

                    bool exited = false;
                    try
                    {
                        exited = process.HasExited;
                    }
                    catch
                    {
                    }

                    if (exited)
                    {
                        StopProcess();
                        message = "Lunar Client 已退出。";
                        return true;
                    }

                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (Exception killError)
                    {
                        PlusLog.Warning("模块", "结束启动失败后的 Lunar 进程失败：" + killError.Message);
                    }

                    ReleaseOnce();
                    Publish(
                        new LunarLaunchStatus(LunarLaunchPhase.Failed, install, failure, null),
                        generation,
                        requireActive: true);
                }
            }
            else
            {
                Publish(
                    new LunarLaunchStatus(LunarLaunchPhase.Failed, install, failure, null),
                    generation,
                    expectedPhase: LunarLaunchPhase.Launching);
            }

            PlusLog.Warning("模块", failure);
            message = failure;
            return false;
        }
    }

    private static bool TryBeginLaunch(
        LunarInstall install,
        out long generation,
        out LunarLaunchStatus status,
        out bool missing)
    {
        lock (Gate)
        {
            generation = 0;
            missing = false;

            if (_current.Phase is LunarLaunchPhase.Launching or LunarLaunchPhase.Running)
            {
                status = _current;
                return false;
            }

            if (!File.Exists(install.ExecutablePath))
            {
                missing = true;
                status = new LunarLaunchStatus(
                    LunarLaunchPhase.Failed,
                    install,
                    "Lunar Client 可执行文件不存在，请重新检测或重新安装。",
                    null);
                _current = status;
                _currentGeneration = 0;
                return false;
            }

            generation = ++_nextGeneration;
            _currentGeneration = generation;
            status = new LunarLaunchStatus(LunarLaunchPhase.Launching, install, "正在启动 Lunar Client……", null);
            _current = status;
            return true;
        }
    }

    private static bool Publish(
        LunarLaunchStatus status,
        long? generation = null,
        LunarLaunchPhase? expectedPhase = null,
        bool requireActive = false)
    {
        lock (Gate)
        {
            if (generation is { } expectedGeneration && expectedGeneration != _currentGeneration) return false;
            if (expectedPhase is { } phase && _current.Phase != phase) return false;
            if (requireActive && _current.Phase is not (LunarLaunchPhase.Launching or LunarLaunchPhase.Running)) return false;
            _current = status;
        }

        Notify(status);
        return true;
    }

    private static void Notify(LunarLaunchStatus status)
    {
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
