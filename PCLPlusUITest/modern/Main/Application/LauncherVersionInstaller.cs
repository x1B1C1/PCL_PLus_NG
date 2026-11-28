// SPDX-License-Identifier: MPL-2.0
// 把 PCL‑Plus 内核的版本恢复请求交给 Living Fork 原生更新流程执行，避免再造一套替换逻辑。
#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using PCLPlus.Core.Update;

namespace PCL;

internal sealed class LauncherVersionInstaller : IVersionInstaller
{
    public bool Install(string packagePath, string? expectedSha256, out string message)
    {
        try
        {
            if (!File.Exists(packagePath))
            {
                message = "安装包不存在，请重新下载。";
                return false;
            }

            string hash = expectedSha256 ?? ComputeHash(packagePath);
            ModLauncherUpdate.ValidateExecutable(packagePath, hash);

            string target = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            {
                message = "找不到当前启动器文件，无法恢复版本。";
                return false;
            }

            string arguments = $"--livingpcl-update {Environment.ProcessId} \"{Path.GetFileName(target)}\" {hash}";
            Process? helper = Process.Start(new ProcessStartInfo(packagePath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(packagePath) ?? Path.GetTempPath()
            });
            if (helper is null)
            {
                message = "无法启动版本替换程序。";
                return false;
            }
            if (helper.WaitForExit(800))
            {
                message = "版本替换程序未能正常启动，安装包可能与当前构建不兼容。";
                return false;
            }

            ModBase.RunInUiWait(() => ModMain.FrmMain?.EndProgram(SendWarning: false));
            message = "正在切换版本，启动器即将重新启动。";
            return true;
        }
        catch (Exception ex)
        {
            message = "无法恢复该版本：" + ex.Message;
            return false;
        }
    }

    private static string ComputeHash(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
