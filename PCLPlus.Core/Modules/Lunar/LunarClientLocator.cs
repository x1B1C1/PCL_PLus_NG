// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Plus contributors.
#nullable enable
using System.Diagnostics;
using System.Threading;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Modules.Lunar;

public sealed record LunarInstall(string ExecutablePath, string Version)
{
    public string Directory => Path.GetDirectoryName(ExecutablePath) ?? "";
    public string DisplayName => string.IsNullOrWhiteSpace(Version) ? "Lunar Client" : "Lunar Client " + Version;
}

/// <summary>
/// Lunar Client 的轻量接入：只负责发现本机安装与启动，不接管其账号、安装器和 IPC。
/// 这样模块出问题不会影响 Java 版本、下载和启动主干。
/// </summary>
public static class LunarClientLocator
{
    private static readonly string[] ExecutableNames =
    [
        "Lunar Client.exe",
        "LunarClient.exe",
        "lunarclient.exe"
    ];

    public static IReadOnlyList<LunarInstall> Find(CancellationToken cancellationToken = default)
    {
        var roots = new List<string>();
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Lunar Client"));
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar Client"));
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".lunarclient"));
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lunar Client"));
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Lunar Client"));

        var found = new List<LunarInstall>();
        foreach (string root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                foreach (string name in ExecutableNames)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    foreach (string file in Directory.EnumerateFiles(root, name, SearchOption.AllDirectories))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (found.Any(item => string.Equals(item.ExecutablePath, file, StringComparison.OrdinalIgnoreCase))) continue;
                        found.Add(new LunarInstall(file, ReadVersion(file)));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                PlusLog.Warning("模块", $"扫描 Lunar Client 目录失败：{error.Message}");
            }
        }

        return found
            .OrderByDescending(item => item.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool Launch(LunarInstall install, out string message)
    {
        using Process? process = Start(install, out message, out _);
        if (process is null) return false;
        PlusLog.Success("模块", "已启动 Lunar Client。");
        message = "已启动 Lunar Client。";
        return true;
    }

    /// <summary>启动 Lunar Client 并返回进程句柄，供生命周期服务订阅 Exited 事件。</summary>
    public static Process? Start(LunarInstall install, out string message, out string? error)
    {
        try
        {
            if (!File.Exists(install.ExecutablePath))
            {
                message = "Lunar Client 可执行文件不存在，请重新检测或重新安装。";
                error = message;
                return null;
            }

            Process process = Process.Start(new ProcessStartInfo(install.ExecutablePath)
            {
                UseShellExecute = true,
                WorkingDirectory = install.Directory
            }) ?? throw new InvalidOperationException("系统没有返回 Lunar Client 进程。");
            message = "已启动 Lunar Client。";
            error = null;
            return process;
        }
        catch (Exception exception)
        {
            message = "启动 Lunar Client 失败：" + exception.Message;
            error = exception.Message;
            PlusLog.Warning("模块", message);
            return null;
        }
    }

    /// <summary>进程退出后释放句柄；不结束进程，也不影响 Lunar Client 自身。</summary>
    public static void Release(Process? process)
    {
        if (process is null) return;
        try
        {
            process.Dispose();
        }
        catch (Exception error)
        {
            PlusLog.Warning("模块", "释放 Lunar Client 进程句柄失败：" + error.Message);
        }
    }

    public static void OpenWebsite()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://www.lunarclient.com/") { UseShellExecute = true });
        }
        catch (Exception error)
        {
            PlusLog.Warning("模块", "打开 Lunar Client 官网失败：" + error.Message);
        }
    }

    private static string ReadVersion(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static void Add(List<string> roots, string path)
    {
        if (Directory.Exists(path) && !roots.Contains(path, StringComparer.OrdinalIgnoreCase)) roots.Add(path);
    }
}
