// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MeloongCore;

namespace PCL;

/// <summary>内置布局分支。二期会由外部 dll 插件实现同一组接口，这里先固定两个内置分支。</summary>
internal sealed record LayoutBranch(string Id, string NameKey, bool BuiltIn);

/// <summary>
/// 布局管理器（配置驱动版）。
/// 当前只在两个内置分支之间切换：<c>pcl_original</c>（原版导航）与 <c>lf</c>（Living Fork 玻璃布局）。
/// 切换时不动主题包、不动玻璃开关、不碰实例与账号。
/// </summary>
internal static class UiLayoutPluginManager
{
    internal const string BaselineLayoutId = "pcl_original";
    internal const string LivingForkLayoutId = "lf";

    private static readonly LayoutBranch[] Branches =
    [
        new(BaselineLayoutId, "Layout.Name.PclOriginal", true),
        new(LivingForkLayoutId, "Layout.Name.LivingFork", true)
    ];

    /// <summary>可用布局。</summary>
    internal static IReadOnlyList<LayoutBranch> Available => Branches;

    /// <summary>当前布局 id（读取时做一次归一，避免配置里写了未知值）。</summary>
    internal static string CurrentId
    {
        get
        {
            var id = LayoutSettings.ActiveLayoutId;
            return Branches.Any(branch => string.Equals(branch.Id, id, StringComparison.OrdinalIgnoreCase))
                ? id
                : BaselineLayoutId;
        }
    }

    /// <summary>布局切换后触发，供设置页刷新显示。</summary>
    internal static event EventHandler? LayoutChanged;

    /// <summary>取布局的显示名（走 <see cref="Lang"/>）。</summary>
    internal static string NameOf(string layoutId)
    {
        var branch = Branches.FirstOrDefault(item => string.Equals(item.Id, layoutId, StringComparison.OrdinalIgnoreCase));
        return Lang.Text(branch?.NameKey ?? "Layout.Name.PclOriginal");
    }

    /// <summary>
    /// 请求切换布局：先弹风险提示（可在设置里关掉），确认后应用并落盘。
    /// </summary>
    /// <returns>真正切换成功返回 true；用户取消或应用失败返回 false。</returns>
    internal static bool RequestSwitch(FormMain window, string layoutId)
    {
        if (!Branches.Any(branch => string.Equals(branch.Id, layoutId, StringComparison.OrdinalIgnoreCase)))
        {
            ModMain.Hint(Lang.Text("Layout.Switch.Failed", layoutId), ModMain.HintType.Red);
            return false;
        }

        if (string.Equals(layoutId, CurrentId, StringComparison.OrdinalIgnoreCase)) return true;

        if (!LayoutSettings.SkipLayoutWarning)
        {
            var answer = ModMain.MyMsgBox(
                Lang.Text("Layout.Switch.Body"),
                Lang.Text("Layout.Switch.Title"),
                Lang.Text("Layout.Switch.Continue"),
                Lang.Text("Layout.Switch.Cancel"),
                IsWarn: true);
            if (answer != 1) return false;
        }

        return TryApply(window, layoutId);
    }

    /// <summary>应用布局并落盘。失败时保持原布局不变。</summary>
    internal static bool TryApply(FormMain? window, string layoutId)
    {
        var previous = LayoutSettings.ActiveLayoutId;
        try
        {
            ApplyCore(window, layoutId);
            LayoutSettings.ActiveLayoutId = layoutId;
            LayoutChanged?.Invoke(null, EventArgs.Empty);
            ModMain.Hint(Lang.Text("Layout.Switch.Success", NameOf(layoutId)), ModMain.HintType.Green);
            return true;
        }
        catch (Exception error)
        {
            Logger.Error(error, $"应用布局失败：{layoutId}");
            LayoutSettings.ActiveLayoutId = previous;
            try
            {
                ApplyCore(window, previous);
            }
            catch (Exception rollbackError)
            {
                Logger.Error(rollbackError, $"回滚布局失败：{previous}");
            }
            ModMain.Hint(Lang.Text("Layout.Switch.Failed", error.Message), ModMain.HintType.Red);
            return false;
        }
    }

    /// <summary>
    /// 布局的真正落地。两种布局共用同一套页面与玻璃外壳，差异只在导航壳的组织方式，
    /// 所以这里统一走 <see cref="FormMain.RefreshGlassShell"/>，让玻璃外壳按当前布局重建。
    /// </summary>
    private static void ApplyCore(FormMain? window, string layoutId)
    {
        var main = window ?? ModMain.FrmMain;
        if (main is null) throw new InvalidOperationException("主窗口尚未创建。");
        main.RefreshGlassShell();
    }
}
