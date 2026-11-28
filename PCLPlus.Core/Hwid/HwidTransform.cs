using System.Security.Cryptography;
using System.Text;

namespace PCLPlus.Core.Hwid;

/// <summary>
/// HWID 变换：以随机偏移与访问密钥派生出比对用密文。
/// 偏移与密钥绝不写入日志、不进入界面文本，仅参与内存计算。
/// </summary>
public static class HwidTransform
{
    /// <summary>允许的偏移集合，校验时随机取一个，降低静态逆向的可复用性。</summary>
    public static readonly int[] Offsets = [3, 4, 5];

    /// <summary>随机取一个偏移值（含两端）。</summary>
    public static int RandomOffset() => Offsets[Random.Shared.Next(Offsets.Length)];

    /// <summary>
    /// 计算变换后的 HWID：密钥摘要作为流密钥，与原版 HWID 逐字节异或后再叠加偏移量，
    /// 结果以 Base64 输出，供白名单文件与内存比对使用。
    /// </summary>
    public static string Compute(string hwid, string key, int offset)
    {
        string secret = string.IsNullOrEmpty(key) ? "bf-guest" : key;
        byte[] stream = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        byte[] source = Encoding.UTF8.GetBytes(hwid + "|" + key);
        byte[] data = new byte[source.Length];
        for (int index = 0; index < source.Length; index++)
        {
            data[index] = (byte)(((source[index] ^ stream[index % stream.Length]) + offset * (index + 1)) & 0xFF);
        }

        return Convert.ToBase64String(data);
    }

    /// <summary>由密钥与偏移派生的短片段，仅用于界面提示“已使用哪个密钥”，不能反推密钥。</summary>
    public static string KeyFragment(string key, int offset)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key + "#bf#" + offset));
        return Convert.ToBase64String(hash)[..12];
    }

    /// <summary>三个偏移量各自的变换候选值，白名单写入与比对都使用这一组。</summary>
    public static IReadOnlyList<string> Candidates(string hwid, string key = "") =>
        Offsets.Select(offset => Compute(hwid, key, offset)).ToArray();
}
