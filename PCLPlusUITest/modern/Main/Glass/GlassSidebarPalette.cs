// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
#nullable enable
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// P1/P2 sidebar palette derived from the current wallpaper.
/// P1 is the single chrome colour used by the collapsed rail; P2 is a vertical gradient
/// cached for the expanded rail (phase 2). Both are frozen and safe to share across threads.
/// </summary>
internal sealed record SidebarPalette(Color Rest, LinearGradientBrush Expanded);

internal static class SidebarPaletteFactory
{
    public static SidebarPalette CreateFallback(bool darkText)
    {
        Color rest = darkText
            ? Color.FromArgb(247, 248, 249, 251)
            : Color.FromArgb(245, 32, 32, 32);
        return new SidebarPalette(rest, BuildGradient(rest, rest, rest));
    }

    public static SidebarPalette? Compute(ImageSource source, bool darkText)
    {
        try
        {
            Color? accent = SampleAccent(source);
            if (accent is null) return null;
            Color rest = TonalTint(accent.Value, darkText);
            (Color top, Color middle, Color bottom) = SampleRightBands(source, darkText, accent.Value);
            return new SidebarPalette(rest, BuildGradient(top, middle, bottom));
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static Color? SampleAccent(ImageSource source)
    {
        const int width = 32, height = 20;
        if (!TryRender(source, width, height, out byte[] pixels, out int stride)) return null;
        double r = 0, g = 0, b = 0, total = 0;
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                int offset = row + x * 4;
                if (pixels[offset + 3] < 16) continue;
                double pb = pixels[offset], pg = pixels[offset + 1], pr = pixels[offset + 2];
                double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                double weight = .15 + (max - min) / 255d;
                r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
            }
        }
        if (total <= 0) return null;
        return Color.FromRgb((byte)(r / total), (byte)(g / total), (byte)(b / total));
    }

    private static (Color Top, Color Middle, Color Bottom) SampleRightBands(ImageSource source, bool darkText, Color accent)
    {
        const int size = 64;
        Color fallback = TonalTint(accent, darkText);
        if (!TryRender(source, size, size, out byte[] pixels, out int stride)) return (fallback, fallback, fallback);
        int startX = (int)(size * .6);
        Color[] bands = new Color[3];
        for (int band = 0; band < 3; band++)
        {
            int startY = band * size / 3;
            int endY = (band + 1) * size / 3;
            double r = 0, g = 0, b = 0, weightSum = 0;
            for (int y = startY; y < endY; y++)
            {
                int row = y * stride;
                for (int x = startX; x < size; x++)
                {
                    int offset = row + x * 4;
                    if (pixels[offset + 3] < 16) continue;
                    double pb = pixels[offset], pg = pixels[offset + 1], pr = pixels[offset + 2];
                    double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                    double weight = .15 + (max - min) / 255d;
                    r += pr * weight; g += pg * weight; b += pb * weight; weightSum += weight;
                }
            }
            bands[band] = weightSum <= 0
                ? fallback
                : TonalTint(Color.FromRgb(
                    (byte)Math.Clamp((int)Math.Round(r / weightSum), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(g / weightSum), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(b / weightSum), 0, 255)), darkText);
        }
        return (bands[0], bands[1], bands[2]);
    }

    private static LinearGradientBrush BuildGradient(Color top, Color middle, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(1, 0),
            EndPoint = new Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop(top, 0));
        brush.GradientStops.Add(new GradientStop(middle, .5));
        brush.GradientStops.Add(new GradientStop(bottom, 1));
        brush.Freeze();
        return brush;
    }

    private static Color TonalTint(Color color, bool darkText)
    {
        double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min, hue = 0;
        if (delta > 0)
        {
            if (max == r) hue = (g - b) / delta % 6;
            else if (max == g) hue = (b - r) / delta + 2;
            else hue = (r - g) / delta + 4;
            hue *= 60;
            if (hue < 0) hue += 360;
        }
        double lightness = (max + min) / 2, saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * lightness - 1));
        double s = Math.Min(saturation, .42), l = darkText ? .88 : .2;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = l - c / 2;
        (double rr, double gg, double bb) = hue switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x)
        };
        return Color.FromArgb(darkText ? (byte)120 : (byte)110,
            (byte)((rr + m) * 255), (byte)((gg + m) * 255), (byte)((bb + m) * 255));
    }

    private static bool TryRender(ImageSource source, int width, int height, out byte[] pixels, out int stride)
    {
        stride = width * 4;
        pixels = Array.Empty<byte>();
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.LowQuality);
        using (DrawingContext context = visual.RenderOpen())
            context.DrawImage(source, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        return true;
    }
}
