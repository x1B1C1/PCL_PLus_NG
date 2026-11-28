namespace PCLPlus.Core.Update;

/// <summary>启动器发布通道：稳定版、Beta、BF 高级通道。</summary>
public enum LauncherChannel
{
    Stable = 0,
    Beta = 1,
    Bf = 2
}

/// <summary>
/// 通道策略：通过 HWID / 创作者密钥校验的机器可以进入 BF 高级通道，
/// 其余机器停留在 Beta 与稳定版，任何情况下都允许在已授权通道之间来回切换。
/// </summary>
public static class ChannelPolicy
{
    public static string DisplayName(LauncherChannel channel) => channel switch
    {
        LauncherChannel.Bf => "BF 高级通道",
        LauncherChannel.Beta => "Beta 通道",
        _ => "稳定版"
    };

    /// <summary>是否具备高级通道资格：命中白名单、内嵌 HWID 或协作者密钥任意一条。</summary>
    public static bool IsAdvanced(Hwid.HwidAccessResult result) => result.Passed;

    /// <summary>校验通过时的默认通道为 BF，未通过时兜底到 Beta。</summary>
    public static LauncherChannel DefaultFor(Hwid.HwidAccessResult result) =>
        IsAdvanced(result) ? LauncherChannel.Bf : LauncherChannel.Beta;

    /// <summary>当前身份可以选择的通道集合。稳定版与 Beta 始终可选，BF 需要校验通过。</summary>
    public static IReadOnlyList<LauncherChannel> AllowedChannels(bool advanced) =>
        advanced
            ? [LauncherChannel.Bf, LauncherChannel.Beta, LauncherChannel.Stable]
            : [LauncherChannel.Beta, LauncherChannel.Stable];

    public static bool CanSwitch(bool advanced, LauncherChannel target) =>
        target == LauncherChannel.Stable || target == LauncherChannel.Beta || advanced;
}
