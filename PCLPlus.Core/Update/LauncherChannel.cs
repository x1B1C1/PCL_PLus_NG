namespace PCLPlus.Core.Update;

/// <summary>启动器发布分支：稳定分支与 Beta 分支。</summary>
public enum LauncherChannel
{
    Stable = 0,
    Beta = 1
}

/// <summary>发布分支策略：两个分支始终可用，界面与更新页共用同一套分支定义。</summary>
public static class ChannelPolicy
{
    public static string DisplayName(LauncherChannel channel) => channel switch
    {
        LauncherChannel.Beta => "Beta 分支",
        _ => "稳定分支"
    };

    public static string Description(LauncherChannel channel) => channel switch
    {
        LauncherChannel.Beta => "接收 Beta 分支构建，可能包含尚未完成验证的改动。",
        _ => "只接收稳定分支构建，优先保证可用性。"
    };

    public static IReadOnlyList<LauncherChannel> AllowedChannels => [LauncherChannel.Stable, LauncherChannel.Beta];

    public static LauncherChannel Normalize(LauncherChannel channel) =>
        channel == LauncherChannel.Beta ? LauncherChannel.Beta : LauncherChannel.Stable;
}
