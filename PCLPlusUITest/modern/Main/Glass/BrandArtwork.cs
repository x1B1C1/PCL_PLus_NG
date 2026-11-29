// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Plus contributors.
using System;
using System.Windows.Media.Imaging;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// 品牌图的装载入口：直接使用原始 <c>PlusLogo.png</c>，不做色调处理。
/// </summary>
internal static class BrandArtwork
{
    public static ImageSource Load(string packUri, int decodePixelWidth)
    {
        BitmapImage source = new();
        source.BeginInit();
        source.UriSource = new Uri(packUri, UriKind.Absolute);
        source.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth > 0) source.DecodePixelWidth = decodePixelWidth;
        source.EndInit();
        source.Freeze();
        return source;
    }
}
