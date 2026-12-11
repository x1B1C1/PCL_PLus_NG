// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// Diagnostic bridge for the P1/P2 wallpaper palette experiment.
/// The switch is off by default. When enabled and a wallpaper is present it only
/// writes the sampled colours to a log and a standalone preview PNG; it never
/// touches the resource dictionary or the live sidebar brushes.
/// </summary>
internal static class SidebarPaletteProbe
{
    private const string SwitchName = "PCL_SIDEBAR_PALETTE_PROBE";
    private const string OutputFolder = "PCL_Plus_SidebarPalette";
    private const string PreviewFile = "PCL_Plus_SidebarPalette.png";
    private const string LogFile = "PCL_Plus_SidebarPalette.log";

    internal static bool IsEnabled
    {
        get
        {
            string value = Environment.GetEnvironmentVariable(SwitchName) ?? "";
            if (value is "1" or "true" or "TRUE" or "True") return true;
            try
            {
                return global::PCL.Settings.Get<bool>("UiSidebarPaletteProbe");
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }
    }

    internal static void Capture(ImageSource? source, bool darkText)
    {
        if (source is null || !IsEnabled) return;
        try
        {
            SidebarPalette? palette = SidebarPaletteFactory.Compute(source, darkText);
            if (palette is null)
            {
                AppendLog("采样失败：没有生成调色板");
                return;
            }
            string folder = Path.Combine(Path.GetTempPath(), OutputFolder);
            Directory.CreateDirectory(folder);
            string preview = Path.Combine(folder, PreviewFile);
            RenderPreview(palette, preview);
            AppendLog(Describe(palette, darkText, preview));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            try
            {
                AppendLog("采样异常：" + error.GetType().Name + "：" + error.Message);
            }
            catch
            {
                // Diagnostics must never disturb the launcher.
            }
        }
    }

    private static string Describe(SidebarPalette palette, bool darkText, string preview)
    {
        StringBuilder text = new();
        text.Append("darkText=").Append(darkText)
            .Append(" P1=").Append(Hex(palette.Rest))
            .Append(" P2=");
        for (int index = 0; index < palette.Expanded.GradientStops.Count; index++)
        {
            if (index > 0) text.Append('/');
            text.Append(Hex(palette.Expanded.GradientStops[index].Color));
        }
        text.Append(" preview=").Append(preview);
        return text.ToString();
    }

    private static void AppendLog(string message)
    {
        string folder = Path.Combine(Path.GetTempPath(), OutputFolder);
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, LogFile),
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine,
            Encoding.UTF8);
    }

    private static string Hex(Color color) =>
        "#" + color.A.ToString("X2") + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");

    private static void RenderPreview(SidebarPalette palette, string path)
    {
        const int width = 560, height = 300, half = width / 2;
        var visual = new DrawingVisual();
        using (DrawingContext context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(palette.Rest), null, new Rect(0, 0, half, height));
            context.DrawRectangle(palette.Expanded, null, new Rect(half, 0, half, height));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, new Rect(0, 0, width, 46));

            Draw(context, "P1  " + Hex(palette.Rest), new Point(16, 9), 20);
            Draw(context, "P2  " + Hex(palette.Expanded.GradientStops[1].Color), new Point(half + 16, 9), 20);
            Draw(context, "P2 stops", new Point(half + 16, height - 58), 14, .8);
            for (int index = 0; index < palette.Expanded.GradientStops.Count; index++)
            {
                GradientStop stop = palette.Expanded.GradientStops[index];
                Draw(context, Hex(stop.Color), new Point(half + 16, 58 + index * 22), 13, .9);
            }
            Draw(context, "P1 / P2 wallpaper palette preview", new Point(16, height - 34), 14, .85);
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Draw(DrawingContext context, string text, Point origin, double size, double opacity = 1)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, Brushes.White, 1.0)
        {
            MaxTextWidth = 520,
            MaxTextHeight = 40
        };
        context.PushOpacity(opacity);
        context.DrawText(formatted, origin);
        context.Pop();
    }
}
