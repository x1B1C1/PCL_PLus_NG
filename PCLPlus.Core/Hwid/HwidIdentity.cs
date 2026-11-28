using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Hwid;

/// <summary>
/// 原版 HWID：读取本机系统标识并做不可逆摘要。
/// 展示给用户的始终是这个原样格式，变换只在校验链路内部进行。
/// </summary>
public static class HwidIdentity
{
    private static string? _cached;

    /// <summary>当前设备的原版 HWID，形如 1A2B-3C4D-5E6F-7A8B-9C0D-1E2F-3A4B-5C6D。</summary>
    public static string Current => _cached ??= Compute();

    /// <summary>把 32 位十六进制串格式化为 8 组 4 位、以短横线连接的展示形式。</summary>
    public static string Format(string hex32) =>
        string.Join('-', Enumerable.Range(0, 8).Select(index => hex32.Substring(index * 4, 4)));

    /// <summary>
    /// 计算本机 HWID：优先使用系统 MachineGuid，读不到时退回机器名，
    /// 再与机器名、逻辑处理器数一起做 SHA-256 截断，避免把原始硬件标识写进任何输出。
    /// </summary>
    public static string Compute()
    {
        string machineGuid = string.Empty;
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            machineGuid = key?.GetValue("MachineGuid") as string ?? string.Empty;
        }
        catch (Exception ex)
        {
            // 读不到注册表时仍然可以算出一个稳定值，不向用户暴露异常细节。
            PlusLog.Warning("身份", "读取本机系统标识失败，已回退到机器信息参与计算。");
            PlusLog.Debug("身份", ex.GetType().Name + ": " + ex.Message);
        }

        string raw = $"{machineGuid}|{Environment.MachineName}|{Environment.ProcessorCount}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        string hex = Convert.ToHexString(hash)[..32];
        return Format(hex);
    }
}
