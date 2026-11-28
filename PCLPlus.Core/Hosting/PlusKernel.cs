using PCLPlus.Core.Diagnostics;
using PCLPlus.Core.Hwid;
using PCLPlus.Core.Multiplayer;
using PCLPlus.Core.Settings;
using PCLPlus.Core.Update;

namespace PCLPlus.Core.Hosting;

/// <summary>
/// PCL‑Plus 业务内核对外的唯一入口。
/// 只承载账号之外的全部业务能力：身份校验、通道策略、版本历史、IPv6 联机与设置存储。
/// 不引用任何 UI 类型，宿主壳通过属性与方法薄薄地接一层即可。
/// </summary>
public sealed class PlusKernel
{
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

    /// <summary>内核数据目录，默认 %APPDATA%\PCL_Plus，与旧版 Plus 保持兼容。</summary>
    public string DataDirectory { get; private set; } = DefaultDataDirectory();

    public HwidStore HwidStore { get; private set; } = null!;
    public HwidVerifier Hwid { get; private set; } = null!;
    public PlusSettingsStore Settings { get; private set; } = null!;
    public UpdatePreferences UpdatePreferences { get; private set; } = new();
    public VersionHistoryService Versions { get; private set; } = null!;
    public Ipv6DirectLink Ipv6 { get; private set; } = null!;
    public MultiplayerGate Gate { get; } = new();

    /// <summary>最近一次身份校验结果。</summary>
    public HwidAccessResult Access { get; private set; } = new(false, false, false, false, 0, string.Empty, string.Empty);

    public LauncherChannel Channel => UpdatePreferences.Channel;

    /// <summary>是否处于高级通道资格（白名单 / 内嵌 HWID / 协作者密钥任一命中）。</summary>
    public bool Advanced => ChannelPolicy.IsAdvanced(Access);

    public event Action? AccessChanged;
    public event Action? ChannelChanged;

    public static string DefaultDataDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCL_Plus");

    /// <summary>
    /// 初始化内核。重复调用是安全的，只有第一次会真正落盘与校验。
    /// </summary>
    /// <param name="dataDirectory">数据目录，留空则使用默认目录。</param>
    /// <param name="currentVersion">当前启动器版本，用于版本历史标记。</param>
    /// <param name="currentPackagePath">当前启动器可执行文件路径，可作为版本恢复的本地包。</param>
    /// <param name="installer">宿主提供的安装器，版本恢复时执行真正的文件替换。</param>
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
            Directory.CreateDirectory(DataDirectory);

            HwidStore = new HwidStore(DataDirectory);
            Hwid = new HwidVerifier(HwidStore);

            Settings = new PlusSettingsStore(Path.Combine(DataDirectory, "plus-settings.json"));
            PlusLog.Verbose = Settings.GetBool(PlusSettingKeys.VerboseLog);
            Settings.Changed += key =>
            {
                if (key == PlusSettingKeys.VerboseLog) PlusLog.Verbose = Settings.GetBool(PlusSettingKeys.VerboseLog);
            };

            _updatePreferencesPath = Path.Combine(DataDirectory, "launcher-update.json");
            UpdatePreferences = UpdatePreferences.Load(_updatePreferencesPath);
            Versions = new VersionHistoryService(DataDirectory, installer);
            Ipv6 = new Ipv6DirectLink();

            Access = Hwid.Check();
            if (!ChannelPolicy.CanSwitch(Advanced, UpdatePreferences.Channel))
            {
                UpdatePreferences.Channel = LauncherChannel.Beta;
                UpdatePreferences.Save(_updatePreferencesPath);
            }

            Versions.EnsureCurrent(
                string.IsNullOrWhiteSpace(currentVersion) ? "0.0.0" : currentVersion,
                UpdatePreferences.Channel,
                currentPackagePath);

            _initialized = true;
            PlusLog.Info("内核", "PCL‑Plus 业务内核已就绪。");
            PlusLog.Info("内核", $"数据目录：{DataDirectory}");
            PlusLog.Info("内核", $"当前通道：{ChannelPolicy.DisplayName(UpdatePreferences.Channel)}");
            PlusLog.Info("身份", $"本机 HWID：{Hwid.DeviceHwid}（来源：{Access.Source}）");
        }
    }

    /// <summary>重新校验身份；传入密钥时只参与本次内存比对。校验后自动收紧通道。</summary>
    public HwidAccessResult RefreshAccess(string? key = null)
    {
        EnsureInitialized();
        Access = Hwid.Check(null, key);
        NormalizeChannel();
        AccessChanged?.Invoke();
        return Access;
    }

    /// <summary>切换发布通道。没有高级资格时不允许进入 BF 通道，返回中文原因。</summary>
    public bool TrySetChannel(LauncherChannel channel, out string message)
    {
        EnsureInitialized();
        if (!ChannelPolicy.CanSwitch(Advanced, channel))
        {
            message = "当前设备未通过高级通道校验，只能使用 Beta 与稳定版。";
            return false;
        }

        if (UpdatePreferences.Channel == channel)
        {
            message = "已经是当前通道。";
            return true;
        }

        UpdatePreferences.Channel = channel;
        UpdatePreferences.Save(_updatePreferencesPath);
        PlusLog.Success("更新", $"发布通道已切换为 {ChannelPolicy.DisplayName(channel)}。");
        ChannelChanged?.Invoke();
        message = $"已切换到{ChannelPolicy.DisplayName(channel)}。";
        return true;
    }

    /// <summary>把当前设备写入白名单（变换 HWID），供高级通道使用。</summary>
    public string BindDevice()
    {
        EnsureInitialized();
        string message = HwidStore.Bind(Hwid.DeviceHwid);
        RefreshAccess();
        return message;
    }

    /// <summary>设定本机访问密钥，只保存哈希。</summary>
    public string SetAccessKey(string key)
    {
        EnsureInitialized();
        string message = HwidStore.SetAccessKey(key);
        RefreshAccess();
        return message;
    }

    public string ClearAccessKey()
    {
        EnsureInitialized();
        string message = HwidStore.ClearAccessKey();
        RefreshAccess();
        return message;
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

    private void NormalizeChannel()
    {
        if (ChannelPolicy.CanSwitch(Advanced, UpdatePreferences.Channel)) return;

        UpdatePreferences.Channel = LauncherChannel.Beta;
        UpdatePreferences.Save(_updatePreferencesPath);
        PlusLog.Warning("更新", "当前身份不再具备高级通道资格，已回落到 Beta 通道。");
        ChannelChanged?.Invoke();
    }

    private void EnsureInitialized()
    {
        if (!_initialized) throw new InvalidOperationException("业务内核尚未初始化。");
    }
}
