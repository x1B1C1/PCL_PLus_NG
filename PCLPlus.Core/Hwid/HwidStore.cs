using System.Security.Cryptography;
using System.Text;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Hwid;

/// <summary>
/// HWID 白名单与访问密钥的本地存储。只落盘变换后的 HWID 与密钥哈希，
/// 明文密钥既不写文件也不写日志。文件位置与 PCL‑Plus 既有约定保持一致，便于平滑迁移。
/// </summary>
public sealed class HwidStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public HwidStore(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        WhitelistPath = Path.Combine(dataDirectory, "bf-whitelist.txt");
        KeyHashPath = Path.Combine(dataDirectory, "bf-key.sha256");
        KeysPath = Path.Combine(dataDirectory, "bf-keys.txt");
    }

    public string DataDirectory { get; }

    /// <summary>白名单文件：每行一个变换 HWID，# 开头为注释。</summary>
    public string WhitelistPath { get; }

    /// <summary>本机访问密钥的 SHA-256 哈希文件。</summary>
    public string KeyHashPath { get; }

    /// <summary>分发给多个协作者的密钥哈希集合，与单密钥文件同时生效。</summary>
    public string KeysPath { get; }

    /// <summary>是否已由开发者手动设定访问密钥（存在有效哈希行），密钥不会自动生成。</summary>
    public bool HasAccessKey
    {
        get
        {
            try
            {
                return File.Exists(KeyHashPath) && File.ReadLines(KeyHashPath).Any(IsDataLine);
            }
            catch (Exception ex)
            {
                PlusLog.Debug("身份", "读取密钥哈希文件失败：" + ex.Message);
                return false;
            }
        }
    }

    /// <summary>
    /// 读取白名单并比对变换后的 HWID（三个偏移各算一次）。
    /// 发现旧版裸 HWID 记录时就地升级为变换格式，本次校验按迁移结果放行。
    /// </summary>
    public bool IsWhitelisted(string hwid)
    {
        try
        {
            if (!File.Exists(WhitelistPath)) return false;

            string[] lines = File.ReadAllLines(WhitelistPath);
            IReadOnlyList<string> candidates = HwidTransform.Candidates(hwid);
            if (lines.Any(line => IsDataLine(line) &&
                                  candidates.Any(candidate =>
                                      string.Equals(line.Trim(), candidate, StringComparison.OrdinalIgnoreCase))))
            {
                return true;
            }

            if (lines.Any(line => IsDataLine(line) && string.Equals(line.Trim(), hwid, StringComparison.OrdinalIgnoreCase)))
            {
                if (TryMigrateLegacyWhitelist(hwid)) return true;
                PlusLog.Warning("身份", "白名单仍是旧版裸 HWID，自动迁移失败，请重新执行本机绑定。");
            }
        }
        catch (Exception ex)
        {
            PlusLog.Warning("身份", "读取白名单失败：" + ex.Message);
        }

        return false;
    }

    /// <summary>把当前设备的变换 HWID（三个偏移候选）写入白名单，返回面向用户的中文结果。</summary>
    public string Bind(string hwid)
    {
        IReadOnlyList<string> candidates = HwidTransform.Candidates(hwid);
        try
        {
            Directory.CreateDirectory(DataDirectory);
            if (File.Exists(WhitelistPath))
            {
                string[] lines = File.ReadAllLines(WhitelistPath);
                if (lines.Any(line => IsDataLine(line) && string.Equals(line.Trim(), hwid, StringComparison.OrdinalIgnoreCase)))
                {
                    return TryMigrateLegacyWhitelist(hwid)
                        ? "已把旧版裸 HWID 升级为变换格式"
                        : "绑定失败：旧版白名单迁移失败，请检查文件权限";
                }

                HashSet<string> existing = lines.Where(IsDataLine)
                                                .Select(line => line.Trim())
                                                .ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (candidates.All(existing.Contains))
                    return "当前设备已在白名单中，无需重复绑定";

                string[] missing = candidates.Where(candidate => !existing.Contains(candidate)).ToArray();
                File.AppendAllText(WhitelistPath,
                    Environment.NewLine + string.Join(Environment.NewLine, missing) + Environment.NewLine,
                    Utf8NoBom);
                PlusLog.Success("身份", "已追加当前设备变换 HWID 到白名单。");
                return "已追加当前设备变换 HWID 到白名单";
            }

            File.WriteAllText(WhitelistPath,
                "# PCL_Plus BF HWID 白名单（变换格式）" + Environment.NewLine +
                "# 每行一个变换 HWID，# 开头为注释；由启动器自动写入。" + Environment.NewLine +
                string.Join(Environment.NewLine, candidates) + Environment.NewLine, Utf8NoBom);
            PlusLog.Success("身份", "已创建白名单文件并写入当前设备变换 HWID。");
            return "已创建白名单文件并写入当前设备变换 HWID";
        }
        catch (Exception ex)
        {
            PlusLog.Warning("身份", "绑定白名单失败：" + ex.Message);
            return "绑定失败：" + ex.Message;
        }
    }

    /// <summary>核验访问密钥：只比对哈希文件，密钥原文不落盘、不写日志。</summary>
    public bool VerifyKey(string key)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(key)) return false;

            string actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())));
            foreach (string path in new[] { KeyHashPath, KeysPath })
            {
                if (!File.Exists(path)) continue;
                foreach (string line in File.ReadLines(path))
                {
                    string text = line.Trim();
                    if (IsDataLine(text) && string.Equals(text, actual, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            PlusLog.Warning("身份", "读取密钥哈希失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>手动设定访问密钥：只保存 SHA-256 十六进制哈希。</summary>
    public string SetAccessKey(string key)
    {
        string text = (key ?? string.Empty).Trim();
        if (text.Length == 0) return "密钥不能为空";

        try
        {
            Directory.CreateDirectory(DataDirectory);
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            File.WriteAllText(KeyHashPath, hash + Environment.NewLine, Utf8NoBom);
            PlusLog.Success("身份", "已设定本机访问密钥哈希。");
            return "访问密钥已设定（仅保存哈希）";
        }
        catch (Exception ex)
        {
            PlusLog.Warning("身份", "设定访问密钥失败：" + ex.Message);
            return "设定失败：" + ex.Message;
        }
    }

    /// <summary>清除本机访问密钥哈希；分发的密钥文件不受影响。</summary>
    public string ClearAccessKey()
    {
        try
        {
            if (!File.Exists(KeyHashPath)) return "当前未设定访问密钥";
            File.Delete(KeyHashPath);
            PlusLog.Info("身份", "已清除本机访问密钥哈希。");
            return "访问密钥已清除";
        }
        catch (Exception ex)
        {
            PlusLog.Warning("身份", "清除访问密钥失败：" + ex.Message);
            return "清除失败：" + ex.Message;
        }
    }

    private static bool IsDataLine(string line)
    {
        string text = line.Trim();
        return text.Length > 0 && !text.StartsWith('#');
    }

    /// <summary>把旧版裸 HWID 行替换为三个偏移候选，保留文件其余内容与顺序。</summary>
    private bool TryMigrateLegacyWhitelist(string hwid)
    {
        try
        {
            IReadOnlyList<string> candidates = HwidTransform.Candidates(hwid);
            string[] lines = File.ReadAllLines(WhitelistPath);
            List<string> output = [];
            bool replaced = false;
            foreach (string line in lines)
            {
                if (IsDataLine(line) && string.Equals(line.Trim(), hwid, StringComparison.OrdinalIgnoreCase))
                {
                    output.AddRange(candidates);
                    replaced = true;
                }
                else
                {
                    output.Add(line);
                }
            }

            if (!replaced) return false;

            File.WriteAllLines(WhitelistPath, output.Distinct(StringComparer.OrdinalIgnoreCase), Utf8NoBom);
            PlusLog.Success("身份", "检测到旧版裸 HWID 白名单，已自动升级为变换格式。");
            return true;
        }
        catch (Exception ex)
        {
            PlusLog.Warning("身份", "旧版白名单迁移失败：" + ex.Message);
            return false;
        }
    }
}
