// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Plus contributors.
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// 品牌图的渲染层着色。只处理内存中的位图，不改写磁盘上的原始资源。
/// </summary>
internal static class BrandArtwork
{
    public static ImageSource LoadBlue(string packUri, int decodePixelWidth)
    {
        BitmapImage source = new();
        source.BeginInit();
        source.UriSource = new Uri(packUri, UriKind.Absolute);
        source.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth > 0) source.DecodePixelWidth = decodePixelWidth;
        source.EndInit();
        source.Freeze();
        return TintBlue(source);
    }

    /// <summary>把图像按亮度映射为蓝色调，保留原始 alpha。</summary>
    public static BitmapSource TintBlue(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int luma = (pixels[i + 2] * 30 + pixels[i + 1] * 59 + pixels[i] * 11) / 100;
            pixels[i] = (byte)Math.Min(255, 40 + luma * 215 / 255);      // B
            pixels[i + 1] = (byte)Math.Min(255, 10 + luma * 150 / 255);  // G
            pixels[i + 2] = (byte)(luma * 40 / 255);                     // R
            // pixels[i + 3] 保持原 alpha。
        }
        WriteableBitmap result = new(width, height, 96, 96, PixelFormats.Bgra32, null);
        result.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        result.Freeze();
        return result;
    }
}
