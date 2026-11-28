// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
#nullable enable
using System;
using MeloongCore;

namespace PCL;

/// <summary>
/// 布局系统的持久化配置。与游戏实例、账号等业务配置分开存放，
/// 只用一份 ini，避免改动既有的 <see cref="Settings"/> 存储结构。
/// </summary>
internal static class LayoutSettings
{
    private const string FileName = "PCL\\Layout.ini";
    private const string Section = "Layout";

    /// <summary>当前生效的布局 id。</summary>
    internal static string ActiveLayoutId
    {
        get => Read("ActiveLayoutId", UiLayoutPluginManager.BaselineLayoutId);
        set => Write("ActiveLayoutId", value);
    }

    /// <summary>切换布局时是否跳过风险提示。</summary>
    internal static bool SkipLayoutWarning
    {
        get => string.Equals(Read("SkipLayoutWarning", "false"), "true", StringComparison.OrdinalIgnoreCase);
        set => Write("SkipLayoutWarning", value ? "true" : "false");
    }

    private static string Read(string key, string fallback)
    {
        try
        {
            return ModBase.ReadIni(Paths.Base + FileName, $"{Section}.{key}", fallback);
        }
        catch (Exception error)
        {
            Logger.Error(error, $"读取布局配置失败：{key}");
            return fallback;
        }
    }

    private static void Write(string key, string value)
    {
        try
        {
            ModBase.WriteIni(Paths.Base + FileName, $"{Section}.{key}", value);
        }
        catch (Exception error)
        {
            Logger.Error(error, $"写入布局配置失败：{key}");
        }
    }
}
