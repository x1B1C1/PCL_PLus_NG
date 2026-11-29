using PCLPlus.Core.Diagnostics;
using PCLPlus.Core.Multiplayer;
using PCLPlus.Core.Settings;
using PCLPlus.Core.Update;

namespace PCLPlus.Core.Hosting;

/// <summary>
/// PCL‑Plus 业务内核对外的唯一入口。
/// 承载发布分支、版本历史、IPv6 联机与设置存储，不引用任何 UI 类型。
/// </summary>
public sealed class PlusKernel
{
    private const string HistorySchema = "2";
    private readonly object _gate = new();
    private bool _initialized;
    private string _updatePreferencesPath = string.Empty;

    private PlusKernel()
    {
    }

    public static PlusKernel Current { get; } = new();

    public bool Initialized
    {
        get
        {
            lock (_gate) return _initialized;
        }
    }

    /// <summary>内核数据目录，默认 %APPDATA%\PCL_Plus。</summary>
    public string DataDirectory { get; private set; } = DefaultDataDirectory();

    public PlusSettingsStore Settings { get; private set; } = null!;
    public UpdatePreferences UpdatePreferences { get; private set; } = new();
    public VersionHistoryService Versions { get; private set; } = null!;
    public Ipv6DirectLink Ipv6 { get; private set; } = null!;
    public PlusLinkCoordinator PlusLink { get; private set; } = null!;
    public MultiplayerGate Gate { get; } = new();

    /// <summary>最近一次运行环境探测结果；未初始化时为空。</summary>
    public SandboxStatus? Sandbox { get; private set; }
    public bool Sandboxed => Sandbox?.WriteRestricted == true;
    public bool Elevated => Sandbox?.Elevated == true;

    public LauncherChannel Channel => UpdatePreferences.Channel;

    public event Action? ChannelChanged;

    public static string DefaultDataDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCL_Plus");

    /// <summary>
    /// 初始化内核。重复调用是安全的，只有第一次会真正落盘。
    /// </summary>
    public void Initialize(
        string? dataDirectory = null,
        string? currentVersion = null,
        string? currentPackagePath = null,
        IVersionInstaller? installer = null)
    {
        lock (_gate)
        {
            if (_initialized) return;

            DataDirectory = string.IsNullOrWhiteSpace(dataDirectory) ? DefaultDataDirectory() : dataDirectory;
            try
            {
                Directory.CreateDirectory(DataDirectory);
            }
            catch (Exception error)
            {
                PlusLog.Warning("内核", "创建数据目录失败：" + error.Message);
            }

            Sandbox = SandboxStatus.Detect(DataDirectory);
            PlusLog.Info("内核", "环境检测：" + Sandbox.Detail);
            if (Sandbox.Sandboxed) PlusLog.Warning("内核", SandboxStatus.RestrictedMessage);

            Settings = new PlusSettingsStore(Path.Combine(DataDirectory, "plus-settings.json"));
            PlusLog.Verbose = Settings.GetBool(PlusSettingKeys.VerboseLog);
            Settings.Changed += key =>
            {
                if (key == PlusSettingKeys.VerboseLog) PlusLog.Verbose = Settings.GetBool(PlusSettingKeys.VerboseLog);
            };

            ResetLegacyVersionHistory();
            CleanupLegacyIdentityFiles();

            _updatePreferencesPath = Path.Combine(DataDirectory, "launcher-update.json");
            UpdatePreferences = UpdatePreferences.Load(_updatePreferencesPath);
            UpdatePreferences.Channel = ChannelPolicy.Normalize(UpdatePreferences.Channel);
            UpdatePreferences.Save(_updatePreferencesPath);

            Versions = new VersionHistoryService(DataDirectory, installer);
            Ipv6 = new Ipv6DirectLink();
            PlusLink = new PlusLinkCoordinator();

            Versions.EnsureCurrent(
                string.IsNullOrWhiteSpace(currentVersion) ? "0.0.0" : currentVersion,
                UpdatePreferences.Channel,
                currentPackagePath);

            _initialized = true;
            PlusLog.Info("内核", "PCL‑Plus 业务内核已就绪。");
            PlusLog.Info("内核", $"数据目录：{DataDirectory}");
            PlusLog.Info("内核", $"当前分支：{ChannelPolicy.DisplayName(UpdatePreferences.Channel)}");
        }
    }

    /// <summary>切换发布分支，稳定分支与 Beta 分支始终可选。</summary>
    public bool TrySetChannel(LauncherChannel channel, out string message)
    {
        EnsureInitialized();
        channel = ChannelPolicy.Normalize(channel);
        if (UpdatePreferences.Channel == channel)
        {
            message = "已经是当前分支。";
            return true;
        }

        UpdatePreferences.Channel = channel;
        UpdatePreferences.Save(_updatePreferencesPath);
        PlusLog.Success("更新", $"发布分支已切换为 {ChannelPolicy.DisplayName(channel)}。");
        ChannelChanged?.Invoke();
        message = $"已切换到{ChannelPolicy.DisplayName(channel)}。";
        return true;
    }

    /// <summary>只更新分支记录，不写内核偏好；供更新页与原生更新通道同步。</summary>
    public void SyncChannel(LauncherChannel channel)
    {
        if (!Initialized) return;
        channel = ChannelPolicy.Normalize(channel);
        if (UpdatePreferences.Channel == channel) return;
        UpdatePreferences.Channel = channel;
        UpdatePreferences.Save(_updatePreferencesPath);
        ChannelChanged?.Invoke();
    }

    /// <summary>启动 IPv6 直连；同时占用互斥闸门，与陶瓦联机互斥。</summary>
    public async Task<string> StartIpv6Async(int? port = null)
    {
        EnsureInitialized();
        if (!Gate.TryAcquire("IPv6 直连", out string blocked))
            throw new InvalidOperationException(blocked);

        try
        {
            int actual = port ?? Settings.GetInt(PlusSettingKeys.Ipv6Port, 25566);
            if (actual is < 1024 or > 65535) actual = 25566;
            return await Ipv6.StartAsync(actual).ConfigureAwait(false);
        }
        catch
        {
            Gate.Release("IPv6 直连");
            throw;
        }
    }

    public async Task StopIpv6Async()
    {
        EnsureInitialized();
        await Ipv6.StopAsync().ConfigureAwait(false);
        Gate.Release("IPv6 直连");
    }

    /// <summary>创建 Plus 原生联机房间；房间能力密钥由邀请码携带，不写入日志。</summary>
    public bool StartPlusLinkHost(int mcPort, out string message)
    {
        EnsureInitialized();
        if (!Gate.TryAcquire("Plus 联机", out message)) return false;
        Ipv6.RefreshAvailability();
        string? address = Ipv6.Availability.Address;
        if (string.IsNullOrWhiteSpace(address))
        {
            message = "当前没有可用的公网 IPv6 地址，Plus 联机暂不可用。";
            Gate.Release("Plus 联机");
            return false;
        }
        if (PlusLink.StartHost(address, mcPort, out message)) return true;
        Gate.Release("Plus 联机");
        return false;
    }

    /// <summary>用好友的 BSK- 邀请码加入 Plus 原生联机房间。</summary>
    public bool JoinPlusLink(string inviteCode, out string message)
    {
        EnsureInitialized();
        if (!Gate.TryAcquire("Plus 联机", out message)) return false;
        Ipv6.RefreshAvailability();
        string? address = Ipv6.Availability.Address;
        if (string.IsNullOrWhiteSpace(address))
        {
            message = "当前没有可用的公网 IPv6 地址，Plus 联机暂不可用。";
            Gate.Release("Plus 联机");
            return false;
        }
        if (PlusLink.Join(inviteCode, address, out message)) return true;
        Gate.Release("Plus 联机");
        return false;
    }

    public bool AcceptPlusLinkAck(string ackCode, out string message)
    {
        EnsureInitialized();
        return PlusLink.AcceptAck(ackCode, out message);
    }

    public void StopPlusLink()
    {
        if (!Initialized) return;
        PlusLink.Stop();
        Gate.Release("Plus 联机");
    }

    /// <summary>陶瓦联机启动前调用，确保没有其他联机方案在运行。</summary>
    public bool TryAcquireTerracotta(out string message)
    {
        EnsureInitialized();
        return Gate.TryAcquire("陶瓦联机", out message);
    }

    public void ReleaseTerracotta()
    {
        if (!Initialized) return;
        Gate.Release("陶瓦联机");
    }

    /// <summary>切换到新仓库后旧版本记录不再有效，首次升级时清空一次。</summary>
    private void ResetLegacyVersionHistory()
    {
        string marker = Path.Combine(DataDirectory, "history-schema.txt");
        try
        {
            if (File.Exists(marker) && File.ReadAllText(marker).Trim() == HistorySchema) return;
            DeleteIfExists(Path.Combine(DataDirectory, "launcher-versions.json"));
            DeleteIfExists(Path.Combine(DataDirectory, "current-version.txt"));
            string packages = Path.Combine(DataDirectory, "packages");
            if (Directory.Exists(packages)) Directory.Delete(packages, true);
            File.WriteAllText(marker, HistorySchema);
            PlusLog.Info("更新", "已清空旧仓库的本地版本记录，版本历史从当前分支重新开始。");
        }
        catch (Exception error)
        {
            PlusLog.Warning("更新", "清理旧版本记录失败：" + error.Message);
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>身份校验能力已下线，顺手清掉旧版本遗留的本地凭据文件。</summary>
    private void CleanupLegacyIdentityFiles()
    {
        foreach (string name in new[] { "bf-key.sha256", "bf-keys.txt", "bf-whitelist.txt" })
        {
            try
            {
                DeleteIfExists(Path.Combine(DataDirectory, name));
            }
            catch (Exception error)
            {
                PlusLog.Warning("内核", $"清理旧身份文件 {name} 失败：{error.Message}");
            }
        }
    }

    private void EnsureInitialized()
    {
        if (!_initialized) throw new InvalidOperationException("业务内核尚未初始化。");
    }
}
