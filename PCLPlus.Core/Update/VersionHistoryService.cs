using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Update;

/// <summary>版本在本地可执行恢复的四种状态。</summary>
public enum VersionRestoreState
{
    /// <summary>就是当前正在运行的版本。</summary>
    Current,

    /// <summary>本地安装包完整，可以直接恢复。</summary>
    ReadyLocal,

    /// <summary>本地没有安装包，但存在下载地址，可以先下载再恢复。</summary>
    NeedsDownload,

    /// <summary>记录过安装包路径但文件已丢失，需要重新获取。</summary>
    MissingFiles
}

/// <summary>一条版本历史记录。</summary>
public sealed class LauncherVersionRecord
{
    public string Version { get; set; } = string.Empty;
    public LauncherChannel Channel { get; set; } = LauncherChannel.Stable;

    /// <summary>本地安装包路径，可为空表示尚未下载。</summary>
    public string? PackagePath { get; set; }

    /// <summary>安装包下载地址，可为空表示只能从本地文件恢复。</summary>
    public string? DownloadUrl { get; set; }

    /// <summary>安装包 SHA-256（十六进制），存在时恢复前必须校验。</summary>
    public string? Sha256 { get; set; }

    public DateTimeOffset RecordedAt { get; set; } = DateTimeOffset.Now;

    public string ChannelName => ChannelPolicy.DisplayName(Channel);
}

/// <summary>某个版本的恢复预览，供界面直接展示状态与按钮可用性。</summary>
public sealed record VersionPreview(LauncherVersionRecord Record, VersionRestoreState State, string Summary)
{
    public bool CanRestore => State is VersionRestoreState.ReadyLocal or VersionRestoreState.NeedsDownload;
}

/// <summary>恢复执行结果。</summary>
public sealed record VersionRestoreResult(bool Success, bool NeedsRestart, string Message);

/// <summary>
/// 安装器抽象：内核只负责校验与决策，真正的文件替换交给宿主已有的更新实现，
/// 避免在内核里再造一套与宿主冲突的安装逻辑。
/// </summary>
public interface IVersionInstaller
{
    bool Install(string packagePath, string? expectedSha256, out string message);
}

/// <summary>
/// 版本历史与恢复服务：持久化历史、判断四种恢复状态、下载并校验安装包，
/// 最后交给宿主安装器执行文件替换。所有面向用户的文案均为中文。
/// </summary>
public sealed class VersionHistoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    private readonly string _historyPath;
    private readonly string _currentPath;
    private readonly string _packageDirectory;
    private readonly IVersionInstaller? _installer;
    private List<LauncherVersionRecord> _records = [];

    public VersionHistoryService(string dataDirectory, IVersionInstaller? installer = null)
    {
        _historyPath = Path.Combine(dataDirectory, "launcher-versions.json");
        _currentPath = Path.Combine(dataDirectory, "current-version.txt");
        _packageDirectory = Path.Combine(dataDirectory, "packages");
        _installer = installer;
        Load();
    }

    /// <summary>按发布时间倒序排列的历史记录。</summary>
    public IReadOnlyList<LauncherVersionRecord> Records =>
        _records.OrderByDescending(record => record.RecordedAt).ToArray();

    /// <summary>当前版本标记；尚未写入过时为 null。</summary>
    public string? CurrentVersion { get; private set; }

    /// <summary>记录一个版本；已存在时更新安装包与哈希，不重复追加。</summary>
    public void Add(LauncherVersionRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.Version)) return;

        LauncherVersionRecord? existing = _records.FirstOrDefault(item =>
            string.Equals(item.Version, record.Version, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            _records.Add(record);
        }
        else
        {
            existing.Channel = record.Channel;
            existing.PackagePath = record.PackagePath ?? existing.PackagePath;
            existing.DownloadUrl = record.DownloadUrl ?? existing.DownloadUrl;
            existing.Sha256 = record.Sha256 ?? existing.Sha256;
        }

        Save();
    }

    /// <summary>把当前运行版本写入标记与历史，只做一次。</summary>
    public void EnsureCurrent(string version, LauncherChannel channel, string? packagePath = null)
    {
        if (string.IsNullOrWhiteSpace(version)) return;

        CurrentVersion = version;
        Add(new LauncherVersionRecord
        {
            Version = version,
            Channel = channel,
            PackagePath = packagePath,
            RecordedAt = DateTimeOffset.Now
        });

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_currentPath)!);
            File.WriteAllText(_currentPath, version);
        }
        catch (Exception ex)
        {
            PlusLog.Warning("更新", "写入当前版本标记失败：" + ex.Message);
        }
    }

    /// <summary>计算全部版本的恢复状态。</summary>
    public IReadOnlyList<VersionPreview> Preview()
    {
        return Records.Select(record => new VersionPreview(record, ResolveState(record), Describe(record))).ToArray();
    }

    /// <summary>
    /// 恢复指定版本：按需下载 → 校验哈希 → 交给宿主安装器替换文件 → 更新当前版本标记。
    /// 任何一步失败都会返回中文原因，不会把原始异常直接抛给界面。
    /// </summary>
    public async Task<VersionRestoreResult> RestoreAsync(
        string version,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        LauncherVersionRecord? record = _records.FirstOrDefault(item =>
            string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase));
        if (record is null) return new VersionRestoreResult(false, false, "版本记录不存在，可能已被清理。");

        VersionRestoreState state = ResolveState(record);
        if (state == VersionRestoreState.Current)
            return new VersionRestoreResult(false, false, "这已经是当前运行的版本。");

        if (state == VersionRestoreState.MissingFiles)
            return new VersionRestoreResult(false, false, "安装包文件已丢失，且没有可用的下载地址。");

        string packagePath = record.PackagePath ?? string.Empty;
        if (state == VersionRestoreState.NeedsDownload)
        {
            if (string.IsNullOrWhiteSpace(record.DownloadUrl))
                return new VersionRestoreResult(false, false, "缺少下载地址，无法获取该版本。");

            try
            {
                packagePath = await DownloadAsync(record, progress, cancellationToken).ConfigureAwait(false);
                record.PackagePath = packagePath;
                Save();
            }
            catch (OperationCanceledException)
            {
                return new VersionRestoreResult(false, false, "下载已取消。");
            }
            catch (Exception ex)
            {
                PlusLog.Warning("更新", $"下载版本 {version} 失败：{ex.Message}");
                return new VersionRestoreResult(false, false, "下载失败，请检查网络后重试。");
            }
        }

        if (!File.Exists(packagePath))
            return new VersionRestoreResult(false, false, "安装包不存在，请重新下载。");

        if (!string.IsNullOrWhiteSpace(record.Sha256))
        {
            string? actual = await ComputeSha256Async(packagePath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actual, record.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                PlusLog.Warning("更新", $"版本 {version} 的安装包校验不通过，已拒绝恢复。");
                return new VersionRestoreResult(false, false, "安装包校验不通过，文件可能已损坏。");
            }
        }

        if (_installer is null)
            return new VersionRestoreResult(false, false, "尚未接入安装器，暂时无法恢复该版本。");

        progress?.Report(1);
        if (!_installer.Install(packagePath, record.Sha256, out string message))
            return new VersionRestoreResult(false, false, string.IsNullOrWhiteSpace(message) ? "安装失败。" : message);

        CurrentVersion = record.Version;
        try
        {
            File.WriteAllText(_currentPath, record.Version);
        }
        catch (Exception ex)
        {
            PlusLog.Debug("更新", "更新版本标记失败：" + ex.Message);
        }

        PlusLog.Success("更新", $"已切换到版本 {record.Version}。");
        return new VersionRestoreResult(true, true, $"已切换到版本 {record.Version}，重新启动后生效。");
    }

    /// <summary>下载安装包到本地 packages 目录，并回报 0–1 的进度。</summary>
    public async Task<string> DownloadAsync(
        LauncherVersionRecord record,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_packageDirectory);
        string target = Path.Combine(_packageDirectory, $"launcher-{Sanitize(record.Version)}.exe");
        string temp = target + ".part";

        using HttpResponseMessage response = await Http
            .GetAsync(record.DownloadUrl!, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long? total = response.Content.Headers.ContentLength;
        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using FileStream output = new(temp, FileMode.Create, FileAccess.Write, FileShare.None);

        byte[] buffer = new byte[80 * 1024];
        long written = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            written += read;
            if (total is > 0) progress?.Report((double)written / total.Value);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        output.Close();

        if (File.Exists(target)) File.Delete(target);
        File.Move(temp, target);

        if (!string.IsNullOrWhiteSpace(record.Sha256))
        {
            string? actual = await ComputeSha256Async(target, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actual, record.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(target);
                throw new InvalidDataException("安装包校验不通过。");
            }
        }

        record.PackagePath = target;
        Save();
        return target;
    }

    private VersionRestoreState ResolveState(LauncherVersionRecord record)
    {
        if (string.Equals(record.Version, CurrentVersion, StringComparison.OrdinalIgnoreCase))
            return VersionRestoreState.Current;

        if (!string.IsNullOrWhiteSpace(record.PackagePath) && File.Exists(record.PackagePath))
            return VersionRestoreState.ReadyLocal;

        if (!string.IsNullOrWhiteSpace(record.PackagePath) && !File.Exists(record.PackagePath))
            return string.IsNullOrWhiteSpace(record.DownloadUrl)
                ? VersionRestoreState.MissingFiles
                : VersionRestoreState.NeedsDownload;

        return string.IsNullOrWhiteSpace(record.DownloadUrl)
            ? VersionRestoreState.MissingFiles
            : VersionRestoreState.NeedsDownload;
    }

    private static string Describe(LauncherVersionRecord record) => record.Version;

    private static async Task<string?> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static string Sanitize(string version)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
            version = version.Replace(invalid, '_');
        return version;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_currentPath))
                CurrentVersion = File.ReadAllText(_currentPath).Trim();

            if (!File.Exists(_historyPath)) return;
            List<LauncherVersionRecord>? loaded =
                JsonSerializer.Deserialize<List<LauncherVersionRecord>>(File.ReadAllText(_historyPath), JsonOptions);
            if (loaded is not null) _records = loaded;
        }
        catch (Exception ex)
        {
            PlusLog.Warning("更新", "读取版本历史失败：" + ex.Message);
            _records = [];
        }
    }

    private void Save()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_historyPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(_historyPath, JsonSerializer.Serialize(_records, JsonOptions));
        }
        catch (Exception ex)
        {
            PlusLog.Warning("更新", "保存版本历史失败：" + ex.Message);
        }
    }
}
