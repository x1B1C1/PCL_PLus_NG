// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Plus contributors.
#nullable enable
using System.Security.Principal;

namespace PCLPlus.Core.Hosting;

/// <summary>
/// 运行环境探测：管理员令牌与数据目录可写性。
/// DSH 沙箱会把子进程限制为只能写工作区，这里用于提前提示用户并以只读模式运行。
/// </summary>
public sealed class SandboxStatus
{
    private SandboxStatus(bool elevated, bool writeRestricted, string dataDirectory, string detail)
    {
        Elevated = elevated;
        WriteRestricted = writeRestricted;
        DataDirectory = dataDirectory;
        Detail = detail;
    }

    public bool Elevated { get; }
    public bool WriteRestricted { get; }
    public string DataDirectory { get; }
    public string Detail { get; }

    public bool Sandboxed => WriteRestricted;

    public const string RestrictedMessage =
        "当前处于DS沙箱环境，非管理员权限无法写入%APPDATA%数据目录，必须以管理员权限运行启动器。";

    public static SandboxStatus Detect(string dataDirectory)
    {
        bool elevated = false;
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            // 令牌查询失败按非管理员处理，不影响后续只读运行。
        }

        bool writable = Probe(dataDirectory);
        string detail = $"数据目录：{dataDirectory}；管理员权限：{elevated}；数据目录可写：{writable}";
        return new SandboxStatus(elevated, !writable, dataDirectory, detail);
    }

    private static bool Probe(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, ".write-probe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "pclplus");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
