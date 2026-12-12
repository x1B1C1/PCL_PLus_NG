// SPDX-License-Identifier: MPL-2.0
// PCL_Plus · 基岩版自定义 GDK 便携版目录。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCLPlus.Core.Modules.Bedrock;

/// <summary>
///     保存用户手工添加的 GDK 便携版目录。路径只用于扫描，不复制、不移动游戏文件。
/// </summary>
public static class BedrockCustomPaths
{
    private const int MaxPaths = 32;

    private static string StorePath
    {
        get
        {
            // 便携/测试场景可显式指定文件；未设置时使用当前用户的可写目录。
            string? custom = Environment.GetEnvironmentVariable("PCL_BEDROCK_PATHS_FILE");
            if (!string.IsNullOrWhiteSpace(custom)) return Path.GetFullPath(custom);

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PCL_Plus",
                "bedrock-paths.json");
        }
    }

    /// <summary>读取已保存的目录；文件损坏时返回空列表，不影响自动检测。</summary>
    public static IReadOnlyList<string> Load()
    {
        try
        {
            if (!File.Exists(StorePath)) return [];

            var paths = JsonSerializer.Deserialize<List<string>>(
                File.ReadAllText(StorePath).TrimStart('\uFEFF'));
            return paths is null ? [] : Normalize(paths).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>添加一个目录；已存在或无法访问时返回 <c>false</c> 并给出原因。</summary>
    public static bool Add(string? path, out string? error)
    {
        error = null;
        var normalized = Normalize(path, requireExists: true);
        if (normalized is null)
        {
            error = "请选择一个存在的文件夹。";
            return false;
        }

        var paths = Load().ToList();
        if (paths.Any(item => string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            error = "这个目录已经在自定义路径里了。";
            return false;
        }

        if (paths.Count >= MaxPaths)
        {
            error = $"自定义路径最多 {MaxPaths} 个，请先移除不用的目录。";
            return false;
        }

        paths.Add(normalized);
        return Save(paths, out error);
    }

    /// <summary>移除一个目录；不存在时也视为成功。</summary>
    public static bool Remove(string? path, out string? error)
    {
        error = null;
        // 目录可能已在资源管理器里被删除；仍然允许移除对应的旧记录。
        var normalized = Normalize(path, requireExists: false);
        if (normalized is null) return true;

        var paths = Load()
            .Where(item => !string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return Save(paths, out error);
    }

    private static bool Save(IReadOnlyList<string> paths, out string? error)
    {
        error = null;
        try
        {
            var folder = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrWhiteSpace(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(paths, new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception ex)
        {
            error = "保存自定义路径失败：" + ex.Message;
            return false;
        }
    }

    private static IEnumerable<string> Normalize(IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var normalized = Normalize(path, requireExists: false);
            if (normalized is not null && seen.Add(normalized)) yield return normalized;
        }
    }

    private static string? Normalize(string? path, bool requireExists)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            var full = Path.GetFullPath(path.Trim());
            if (requireExists && !Directory.Exists(full)) return null;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
