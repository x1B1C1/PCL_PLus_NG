// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace PCL;

/// <summary>
/// 文本访问器：所有面向用户的文案都从这里取。
/// 资源字典按语言放在 <c>modern/Main/Localization/Strings.{culture}.xaml</c>，
/// 缺少键时回退到 zh-CN，再回退到键名本身（不再出现满屏英文键）。
/// </summary>
internal static class Lang
{
    private const string FallbackCulture = "zh-CN";
    private const string ResourceBase = "Localization/Strings";

    private static readonly Dictionary<string, ResourceDictionary> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Current = new(StringComparer.OrdinalIgnoreCase);
    private static string _culture = FallbackCulture;

    /// <summary>当前生效的语言（BCP-47，例如 zh-CN / en-US）。</summary>
    internal static string Culture => _culture;

    /// <summary>切换语言并重建查找表。</summary>
    internal static void Apply(string? culture)
    {
        var target = Normalize(culture);
        if (string.Equals(target, _culture, StringComparison.OrdinalIgnoreCase) && Current.Count > 0) return;
        _culture = target;
        Current.Clear();
        LoadInto(target, Current);
    }

    /// <summary>按 key 取文本；缺键时用 fallback。</summary>
    internal static string Text(string key, string? fallback = null)
    {
        EnsureLoaded();
        if (Current.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value)) return value;
        if (!string.Equals(_culture, FallbackCulture, StringComparison.OrdinalIgnoreCase))
        {
            var fallbackTable = FallbackTable();
            if (fallbackTable.TryGetValue(key, out var fallbackValue) && !string.IsNullOrEmpty(fallbackValue)) return fallbackValue;
        }
        return fallback ?? key;
    }

    /// <summary>按 key 取文本并做 <see cref="string.Format(string,object[])"/> 替换。</summary>
    internal static string Text(string key, params object?[] args) => string.Format(Text(key), args);

    private static Dictionary<string, string>? _fallbackTable;

    private static Dictionary<string, string> FallbackTable()
    {
        if (_fallbackTable is not null) return _fallbackTable;
        _fallbackTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        LoadInto(FallbackCulture, _fallbackTable);
        return _fallbackTable;
    }

    private static void EnsureLoaded()
    {
        if (Current.Count > 0) return;
        Apply(_culture);
        if (Current.Count == 0) Apply(FallbackCulture);
    }

    private static string Normalize(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture)) return FallbackCulture;
        var text = culture.Trim().Replace('_', '-');
        if (text.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return text.Contains("TW", StringComparison.OrdinalIgnoreCase) || text.Contains("HK", StringComparison.OrdinalIgnoreCase)
                ? "zh-TW"
                : "zh-CN";
        if (text.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en-US";
        return text;
    }

    private static void LoadInto(string culture, Dictionary<string, string> target)
    {
        var dictionary = Load(culture);
        if (dictionary is null) return;
        foreach (var key in dictionary.Keys)
        {
            if (key is string name && dictionary[key] is string text) target[name] = text;
        }
    }

    private static ResourceDictionary? Load(string culture)
    {
        if (Cache.TryGetValue(culture, out var cached)) return cached;
        ResourceDictionary? dictionary = null;
        try
        {
            var uri = new Uri($"/PCL-Living-Fork.Modern;component/{ResourceBase}.{culture}.xaml", UriKind.Relative);
            dictionary = new ResourceDictionary { Source = uri };
        }
        catch (Exception error)
        {
            Logger.Error(error, $"加载语言资源失败：{culture}");
        }
        Cache[culture] = dictionary!;
        return dictionary;
    }
}
