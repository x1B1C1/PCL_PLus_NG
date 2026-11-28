using System.Reflection;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Hwid;

/// <summary>一次 HWID 校验的结果。偏移与变换密文仅供内部判定，不参与界面展示与日志输出。</summary>
public sealed record HwidAccessResult(
    bool Passed,
    bool ByWhitelist,
    bool ByEmbedded,
    bool ByKey,
    int Offset,
    string KeyFragment,
    string Transformed)
{
    /// <summary>面向用户的中文来源说明。</summary>
    public string Source => DescribeSource(ByWhitelist, ByEmbedded, ByKey);

    public static string DescribeSource(bool whitelist, bool embedded, bool key) =>
        whitelist ? "白名单（变换 HWID）"
        : embedded ? "程序集内嵌 HWID"
        : key ? "协作者密钥"
        : "未命中任何来源";
}

/// <summary>
/// 统一校验入口：白名单（变换 HWID）、程序集内嵌 HWID、协作者密钥三条路径。
/// 只要命中任意一条即视为通过；三条都不命中时内核仍然可用，只是停留在普通通道。
/// </summary>
public sealed class HwidVerifier(HwidStore store)
{
    private readonly HwidStore _store = store;

    public string DeviceHwid => HwidIdentity.Current;

    /// <summary>
    /// 构建时由发布脚本写入的程序集元数据 HWID。
    /// 依次检查启动器程序集与内核程序集，未写入时返回空字符串。
    /// </summary>
    public string EmbeddedHwid
    {
        get
        {
            foreach (Assembly? assembly in new[] { Assembly.GetEntryAssembly(), typeof(HwidVerifier).Assembly })
            {
                if (assembly is null) continue;
                try
                {
                    string value = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                                           .FirstOrDefault(attribute => attribute.Key is "BfHwid" or "PCLPlusHwid")
                                           ?.Value ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(value)) return value;
                }
                catch (Exception ex)
                {
                    PlusLog.Debug("身份", "读取内嵌 HWID 失败：" + ex.Message);
                }
            }

            return string.Empty;
        }
    }

    public bool EmbeddedMatches(string? hwid = null)
    {
        string embedded = EmbeddedHwid;
        return !string.IsNullOrWhiteSpace(embedded) &&
               string.Equals(embedded, hwid ?? DeviceHwid, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 执行一次完整校验。<paramref name="key"/> 为界面输入的协作者密钥，只参与内存比对。
    /// 日志只记录“通过 / 未通过 + 来源”，不记录偏移、密钥或变换密文。
    /// </summary>
    public HwidAccessResult Check(string? hwid = null, string? key = null)
    {
        string raw = string.IsNullOrWhiteSpace(hwid) ? DeviceHwid : hwid;
        int offset = HwidTransform.RandomOffset();

        bool byWhitelist = _store.IsWhitelisted(raw);
        bool byEmbedded = EmbeddedMatches(raw);
        bool byKey = !string.IsNullOrWhiteSpace(key) && _store.VerifyKey(key);
        bool passed = byWhitelist || byEmbedded || byKey;

        string fragment = string.IsNullOrWhiteSpace(key) ? string.Empty : HwidTransform.KeyFragment(key, offset);
        string transformed = HwidTransform.Compute(raw, key ?? string.Empty, offset);

        PlusLog.Write(passed ? PlusLogLevel.Success : PlusLogLevel.Warning, "身份",
            $"HWID 校验{(passed ? "通过" : "未通过")}，来源：{HwidAccessResult.DescribeSource(byWhitelist, byEmbedded, byKey)}");

        return new HwidAccessResult(passed, byWhitelist, byEmbedded, byKey, offset, fragment, transformed);
    }
}
