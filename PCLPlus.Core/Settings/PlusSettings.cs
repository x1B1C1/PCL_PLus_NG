using System.Text.Json;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Settings;

/// <summary>设置项的控件类型，UI 层据此复用原生开关或输入框。</summary>
public enum PlusSettingKind
{
    Toggle,
    Number
}

/// <summary>一条 Plus 业务设置的定义，界面文案与原生设置页保持同一套中文措辞。</summary>
public sealed record PlusSettingDefinition(
    string Key,
    string Group,
    string Title,
    string Description,
    PlusSettingKind Kind,
    string DefaultValue,
    int Minimum = 0,
    int Maximum = 0);

/// <summary>内核设置键常量，避免界面与内核各写一份字符串。</summary>
public static class PlusSettingKeys
{
    public const string Ipv6Port = "plus.multiplayer.ipv6-port";
    public const string VerboseLog = "plus.diagnostics.verbose";
}

/// <summary>
/// 当前真正落地、会被内核读取并生效的 Plus 设置目录。
/// 没有实际行为的开关不会出现在这里，界面也就不会出现空按钮。
/// </summary>
public static class PlusSettingsCatalog
{
    public static readonly IReadOnlyList<PlusSettingDefinition> Items =
    [
        new(PlusSettingKeys.Ipv6Port, "联机与网络", "IPv6 直连端口",
            "启动 IPv6 直连时监听的本地端口，对端通过 [地址]:端口 接入。", PlusSettingKind.Number, "25566", 1024, 65535),
        new(PlusSettingKeys.VerboseLog, "日志与诊断", "记录详细日志",
            "在内核日志中记录调试细节，排查问题时再打开。", PlusSettingKind.Toggle, "false")
    ];

    public static IReadOnlyList<IGrouping<string, PlusSettingDefinition>> Groups =>
        Items.GroupBy(item => item.Group).ToArray();
}

/// <summary>
/// 轻量键值设置存储：JSON 落盘、线程安全、变更即时通知。
/// 只保存内核自己的业务设置，不接管 LF 的个性化设置。
/// </summary>
public sealed class PlusSettingsStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly string _path;

    public PlusSettingsStore(string path)
    {
        _path = path;
        Load();
    }

    /// <summary>任一设置变更时触发，参数为设置键。</summary>
    public event Action<string>? Changed;

    public string Get(string key, string fallback)
    {
        lock (_gate)
        {
            return _values.TryGetValue(key, out string? value) ? value : fallback;
        }
    }

    public bool GetBool(string key)
    {
        return bool.TryParse(Get(key, "false"), out bool value) && value;
    }

    public int GetInt(string key, int fallback)
    {
        return int.TryParse(Get(key, fallback.ToString()), out int value) ? value : fallback;
    }

    public void Set(string key, string value)
    {
        lock (_gate)
        {
            if (_values.TryGetValue(key, out string? existing) && existing == value) return;
            _values[key] = value;
            SaveLocked();
        }

        Changed?.Invoke(key);
    }

    public void SetBool(string key, bool value) => Set(key, value ? "true" : "false");

    public void SetInt(string key, int value) => Set(key, value.ToString());

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            Dictionary<string, string>? loaded =
                JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path));
            if (loaded is null) return;

            foreach ((string key, string value) in loaded) _values[key] = value;
        }
        catch (Exception ex)
        {
            PlusLog.Warning("设置", "读取内核设置失败，已使用默认值：" + ex.Message);
        }
    }

    private void SaveLocked()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(_path, JsonSerializer.Serialize(_values, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            PlusLog.Warning("设置", "保存内核设置失败：" + ex.Message);
        }
    }
}
