namespace PCLPlus.Core.Update;

/// <summary>启动器发布分支：稳定分支、Beta 分支与 LF 分支。</summary>
public enum LauncherChannel
{
    Stable = 0,
    Beta = 1,
    Lf = 2
}

/// <summary>发布分支策略：分支由用户在更新页直接选择，界面与更新页共用同一套定义。</summary>
public static class ChannelPolicy
{
    public static string DisplayName(LauncherChannel channel) => channel switch
    {
        LauncherChannel.Beta => "Beta 分支",
        LauncherChannel.Lf => "LF 分支",
        _ => "稳定分支"
    };

    public static string Description(LauncherChannel channel) => channel switch
    {
        LauncherChannel.Beta => "接收 Beta 分支构建，可能包含尚未完成验证的改动。",
        LauncherChannel.Lf => "接收 PCL Plus 自建仓库的 LF 分支构建，用于跟随本项目的界面与内核改动。",
        _ => "只接收稳定分支构建，优先保证可用性。"
    };

    public static IReadOnlyList<LauncherChannel> AllowedChannels =>
        [LauncherChannel.Stable, LauncherChannel.Beta, LauncherChannel.Lf];

    public static LauncherChannel Normalize(LauncherChannel channel) => channel switch
    {
        LauncherChannel.Beta => LauncherChannel.Beta,
        LauncherChannel.Lf => LauncherChannel.Lf,
        _ => LauncherChannel.Stable
    };
}
