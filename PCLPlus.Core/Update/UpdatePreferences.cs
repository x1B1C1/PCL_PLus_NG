using System.Text.Json;
using System.Text.Json.Serialization;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Update;

/// <summary>
/// OTA 更新偏好。只保留真实生效的四项能力，不包含任何未落地的更新源选项。
/// </summary>
public sealed class UpdatePreferences
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>启动后自动检查更新。</summary>
    public bool AutoCheck { get; set; } = true;

    /// <summary>发现新版本后自动下载安装包。</summary>
    public bool AutoDownload { get; set; }

    /// <summary>安装前再次确认。</summary>
    public bool ConfirmBeforeInstall { get; set; } = true;

    /// <summary>安装完成后自动重启启动器。</summary>
    public bool RestartAfterInstall { get; set; } = true;

    /// <summary>当前发布通道，由 HWID 校验结果决定可选范围。</summary>
    public LauncherChannel Channel { get; set; } = LauncherChannel.Beta;

    public static UpdatePreferences Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new UpdatePreferences();
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<UpdatePreferences>(json, JsonOptions) ?? new UpdatePreferences();
        }
        catch (Exception ex)
        {
            PlusLog.Warning("更新", "读取更新设置失败，已使用默认值：" + ex.Message);
            return new UpdatePreferences();
        }
    }

    public void Save(string path)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            PlusLog.Warning("更新", "保存更新设置失败：" + ex.Message);
        }
    }
}
