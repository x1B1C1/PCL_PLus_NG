// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// Default-off P0 diagnostics for the shell refresh loop. This class must never
/// change control flow or call SetState itself; it only observes snapshots.
/// </summary>
internal static class GlassRefreshDiagnostics
{
    private const int SummaryEveryRows = 100;
    private const long MaxCsvBytes = 8L * 1024 * 1024;

    private static readonly object Gate = new();
    private static readonly bool Enabled =
        string.Equals(Environment.GetEnvironmentVariable("PCL_REFRESH_DIAG"), "1", StringComparison.Ordinal);

    private static readonly string Folder = ResolveFolder();
    private static StreamWriter? _writer;
    private static bool _csvClosed;
    private static long _lastRefreshTimestamp;
    private static GlassLauncherViewState? _previous;

    private static long _buildCount;
    private static long _equalCount;
    private static long _changedCount;
    private static long _buildTicks;
    private static long _setStateTicks;
    private static long _refreshTicks;
    private static long _maxBuild;
    private static long _maxSetState;
    private static long _maxRefresh;
    private static int _rowsSinceSummary;
    private static readonly Dictionary<string, long> ChangedFields = new(StringComparer.Ordinal);
    private static Dictionary<string, long>? _fallbackChangedFields;
    private static long _fallbackCount;
    private static long _fallbackChangedCount;
    private static readonly Dictionary<RefreshReason, long> RequestedReasons = new();
    private static readonly Dictionary<RefreshReason, long> CompletedReasons = new();
    private static readonly List<long> BuildSamples = new();
    private static readonly List<long> SetStateSamples = new();
    private static readonly List<long> RefreshSamples = new();
    private static readonly List<double> IntervalSamples = new();

    private static long _paletteCount;
    private static long _paletteHits;
    private static long _paletteBuilds;
    private static long _paletteTicks;
    private static long _maxPalette;

    internal static bool IsEnabled => Enabled;

    internal static void OnRefreshRequested(RefreshReason reasons, bool forcePreferences)
    {
        if (!Enabled || reasons == RefreshReason.None) return;
        try
        {
            lock (Gate)
            {
                foreach (RefreshReason reason in Split(reasons))
                {
                    RequestedReasons[reason] = RequestedReasons.TryGetValue(reason, out long count) ? count + 1 : 1;
                }
            }
        }
        catch
        {
        }
    }

    internal static void OnRefresh(GlassLauncherViewState next, long buildTicks, long setStateTicks, long totalTicks,
        RefreshReason reasons = RefreshReason.None, bool forcePreferences = false)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                long now = Stopwatch.GetTimestamp();
                double interval = _lastRefreshTimestamp == 0
                    ? 0
                    : ToMilliseconds(now - _lastRefreshTimestamp);
                _lastRefreshTimestamp = now;

                List<string> changed = new(8);
                bool imageRefChanged = false;
                bool equal = EqualsState(_previous, next, changed, ref imageRefChanged);
                bool equalWithoutImages = equal || (changed.Count > 0 && AllImageRefs(changed));

                _buildCount++;
                if (equal) _equalCount++; else _changedCount++;
                _buildTicks += buildTicks;
                _setStateTicks += setStateTicks;
                _refreshTicks += totalTicks;
                _maxBuild = Math.Max(_maxBuild, buildTicks);
                _maxSetState = Math.Max(_maxSetState, setStateTicks);
                _maxRefresh = Math.Max(_maxRefresh, totalTicks);
                foreach (RefreshReason reason in Split(reasons))
                {
                    CompletedReasons[reason] = CompletedReasons.TryGetValue(reason, out long reasonCount) ? reasonCount + 1 : 1;
                }
                if (BuildSamples.Count < 10000)
                {
                    BuildSamples.Add(buildTicks);
                    SetStateSamples.Add(setStateTicks);
                    RefreshSamples.Add(totalTicks);
                    IntervalSamples.Add(interval);
                }
                foreach (string field in changed)
                    ChangedFields[field] = ChangedFields.TryGetValue(field, out long count) ? count + 1 : 1;

                // Stage3: fallback-only field drift. This is read-only diagnostics;
                // it never affects the refresh decision or the applied state.
                if (reasons == RefreshReason.Fallback)
                {
                    _fallbackCount++;
                    if (changed.Count > 0) _fallbackChangedCount++;
                    Dictionary<string, long> fields = _fallbackChangedFields ??= new(StringComparer.Ordinal);
                    foreach (string field in changed)
                        fields[field] = fields.TryGetValue(field, out long count) ? count + 1 : 1;
                }

                _previous = next;
                WriteRow(now, interval, buildTicks, setStateTicks, totalTicks,
                    equal, equalWithoutImages, imageRefChanged, changed, reasons, forcePreferences);

                _rowsSinceSummary++;
                if (_rowsSinceSummary >= SummaryEveryRows) WriteSummary();
            }
        }
        catch
        {
            // Diagnostics must never break the launcher.
        }
    }

    internal static PaletteScope BeginPalette()
    {
        if (!Enabled) return PaletteScope.Disabled;
        return new PaletteScope(Stopwatch.GetTimestamp());
    }

    private static void OnPalette(bool hit, long elapsedTicks)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                _paletteCount++;
                if (hit) _paletteHits++; else _paletteBuilds++;
                _paletteTicks += elapsedTicks;
                _maxPalette = Math.Max(_maxPalette, elapsedTicks);
            }
        }
        catch
        {
        }
    }

    private static string ResolveFolder()
    {
        string? overrideFolder = Environment.GetEnvironmentVariable("PCL_REFRESH_DIAG_OUT");
        if (!string.IsNullOrWhiteSpace(overrideFolder)) return overrideFolder;
        return Path.Combine(Path.GetTempPath(), "PCL_Plus_RefreshDiag");
    }

    private static void WriteRow(long ts, double interval, long buildTicks, long setStateTicks, long totalTicks,
        bool equal, bool equalWithoutImages, bool imageRefChanged, List<string> changed,
        RefreshReason reasons, bool forcePreferences)
    {
        if (_csvClosed) return;
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, "refresh_diag.csv");
        if (_writer is null)
        {
            FileInfo info = new(path);
            if (info.Exists && info.Length > MaxCsvBytes)
            {
                _csvClosed = true;
                return;
            }
            _writer = new StreamWriter(path, append: true, new UTF8Encoding(false));
            if (info.Length == 0)
                _writer.WriteLine("ts_ms,interval_ms,build_ms,set_state_ms,refresh_ms,equal,equal_without_images,image_ref,changed_count,changed_fields,trigger_reasons,force_preferences");
            _writer.Flush();
        }
        _writer.WriteLine(string.Join(",",
            ts.ToString(CultureInfo.InvariantCulture),
            interval.ToString("F4", CultureInfo.InvariantCulture),
            ToMilliseconds(buildTicks).ToString("F4", CultureInfo.InvariantCulture),
            ToMilliseconds(setStateTicks).ToString("F4", CultureInfo.InvariantCulture),
            ToMilliseconds(totalTicks).ToString("F4", CultureInfo.InvariantCulture),
            equal ? "1" : "0",
            equalWithoutImages ? "1" : "0",
            imageRefChanged ? "1" : "0",
            changed.Count.ToString(CultureInfo.InvariantCulture),
            string.Join("|", changed),
            ReasonText(reasons),
            forcePreferences ? "1" : "0"));
        _writer.Flush();
        if (_writer.BaseStream.Length > MaxCsvBytes)
        {
            _writer.Dispose();
            _writer = null;
            _csvClosed = true;
        }
    }

    private static void WriteSummary()
    {
        Directory.CreateDirectory(Folder);
        StringBuilder text = new();
        double count = Math.Max(1, _buildCount);
        text.AppendLine("state_build_count=" + _buildCount);
        text.AppendLine("state_equal_count=" + _equalCount);
        text.AppendLine("state_changed_count=" + _changedCount);
        text.AppendLine("state_equal_ratio=" + (_equalCount / count).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("build_avg_ms=" + ToMilliseconds(_buildTicks / count).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("build_p95_ms=" + ToMilliseconds(PercentileTicks(BuildSamples, 0.95)).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("build_max_ms=" + ToMilliseconds(_maxBuild).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("set_state_avg_ms=" + ToMilliseconds(_setStateTicks / count).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("set_state_p95_ms=" + ToMilliseconds(PercentileTicks(SetStateSamples, 0.95)).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("set_state_max_ms=" + ToMilliseconds(_maxSetState).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("refresh_avg_ms=" + ToMilliseconds(_refreshTicks / count).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("refresh_p95_ms=" + ToMilliseconds(PercentileTicks(RefreshSamples, 0.95)).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("refresh_max_ms=" + ToMilliseconds(_maxRefresh).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("tick_interval_avg_ms=" + (IntervalSamples.Count == 0 ? 0 : IntervalSamples.Average()).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("tick_interval_p95_ms=" + PercentileValues(IntervalSamples, 0.95).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("apply_palette_count=" + _paletteCount);
        text.AppendLine("apply_palette_hit=" + _paletteHits);
        text.AppendLine("apply_palette_build=" + _paletteBuilds);
        text.AppendLine("apply_palette_avg_ms=" + ToMilliseconds(_paletteCount == 0 ? 0 : _paletteTicks / _paletteCount).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("apply_palette_max_ms=" + ToMilliseconds(_maxPalette).ToString("F4", CultureInfo.InvariantCulture));
        foreach (RefreshReason reason in Enum.GetValues<RefreshReason>())
        {
            if (reason == RefreshReason.None) continue;
            RequestedReasons.TryGetValue(reason, out long requested);
            CompletedReasons.TryGetValue(reason, out long completed);
            if (requested == 0 && completed == 0) continue;
            text.AppendLine("reason_" + reason + "_requested=" + requested);
            text.AppendLine("reason_" + reason + "_completed=" + completed);
        }
        text.AppendLine("top_changed_fields:");
        foreach (KeyValuePair<string, long> pair in SortChangedFields())
            text.AppendLine(pair.Key + "=" + pair.Value);
        File.WriteAllText(Path.Combine(Folder, "refresh_diag_summary.txt"), text.ToString(), new UTF8Encoding(false));
        WriteFallbackSummary();
    }

    private static void WriteFallbackSummary()
    {
        StringBuilder text = new();
        text.AppendLine("fallback_refresh_count=" + _fallbackCount);
        text.AppendLine("fallback_changed_count=" + _fallbackChangedCount);
        text.AppendLine("fallback_equal_count=" + (_fallbackCount - _fallbackChangedCount));
        text.AppendLine("fallback_changed_ratio=" +
            (_fallbackCount == 0 ? "0" : (_fallbackChangedCount / (double)_fallbackCount).ToString("F4", CultureInfo.InvariantCulture)));

        text.AppendLine("top_fallback_changed_fields:");
        if (_fallbackChangedFields is not null)
        {
            List<KeyValuePair<string, long>> fields = new(_fallbackChangedFields);
            fields.Sort((left, right) => right.Value.CompareTo(left.Value));
            if (fields.Count > 30) fields.RemoveRange(30, fields.Count - 30);
            foreach (KeyValuePair<string, long> pair in fields)
            {
                string ratio = _fallbackCount == 0
                    ? "0"
                    : (pair.Value / (double)_fallbackCount).ToString("F4", CultureInfo.InvariantCulture);
                text.AppendLine(pair.Key + "=" + pair.Value + " (" + ratio + ")");
            }
        }

        File.WriteAllText(Path.Combine(Folder, "fallback_only_summary.txt"), text.ToString(), new UTF8Encoding(false));
    }

    private static IEnumerable<RefreshReason> Split(RefreshReason reasons)
    {
        foreach (RefreshReason reason in Enum.GetValues<RefreshReason>())
        {
            if (reason != RefreshReason.None && (reasons & reason) == reason) yield return reason;
        }
    }

    private static string ReasonText(RefreshReason reasons)
    {
        if (reasons == RefreshReason.None) return "None";
        return string.Join("|", Split(reasons));
    }

    private static List<KeyValuePair<string, long>> SortChangedFields()
    {
        List<KeyValuePair<string, long>> fields = new(ChangedFields);
        fields.Sort((left, right) => right.Value.CompareTo(left.Value));
        if (fields.Count > 30) fields.RemoveRange(30, fields.Count - 30);
        return fields;
    }

    private static bool AllImageRefs(List<string> changed)
    {
        foreach (string field in changed)
        {
            if (field is not ("AccountAvatarRef" or "InstanceIconRef" or "RecentWorldIconRef"))
                return false;
        }
        return true;
    }

    private static bool EqualsState(GlassLauncherViewState? previous, GlassLauncherViewState next,
        List<string> changed, ref bool imageRefChanged)
    {
        changed.Clear();
        imageRefChanged = false;
        if (previous is null)
        {
            changed.Add("first");
            return false;
        }

        Compare(previous.IsHome, next.IsHome, "IsHome", changed);
        Compare(previous.SelectedNavigationId, next.SelectedNavigationId, "SelectedNavigationId", changed);
        Compare(previous.PageTitle, next.PageTitle, "PageTitle", changed);
        Compare(previous.IsResourceList, next.IsResourceList, "IsResourceList", changed);
        Compare(previous.CanGoBack, next.CanGoBack, "CanGoBack", changed);
        Compare(previous.AccountName, next.AccountName, "AccountName", changed);
        CompareImage(previous.AccountAvatar, next.AccountAvatar, "AccountAvatarRef", changed, ref imageRefChanged);
        Compare(previous.HasInstance, next.HasInstance, "HasInstance", changed);
        Compare(previous.InstanceName, next.InstanceName, "InstanceName", changed);
        Compare(previous.InstanceDescription, next.InstanceDescription, "InstanceDescription", changed);
        CompareImage(previous.InstanceIcon, next.InstanceIcon, "InstanceIconRef", changed, ref imageRefChanged);
        Compare(previous.CanLaunch, next.CanLaunch, "CanLaunch", changed);
        Compare(previous.IsLaunching, next.IsLaunching, "IsLaunching", changed);
        Compare(previous.LaunchOptionsAvailable, next.LaunchOptionsAvailable, "LaunchOptionsAvailable", changed);
        Compare(previous.LaunchText, next.LaunchText, "LaunchText", changed);
        Compare(previous.LaunchStatus, next.LaunchStatus, "LaunchStatus", changed);
        Compare(previous.LaunchProgress, next.LaunchProgress, "LaunchProgress", changed);
        Compare(previous.DependencyCheckEnabled, next.DependencyCheckEnabled, "DependencyCheckEnabled", changed);
        Compare(previous.AutoFillEnabled, next.AutoFillEnabled, "AutoFillEnabled", changed);
        Compare(previous.RecentWorldAvailable, next.RecentWorldAvailable, "RecentWorldAvailable", changed);
        Compare(previous.RecentWorldName, next.RecentWorldName, "RecentWorldName", changed);
        Compare(previous.RecentWorldDetail, next.RecentWorldDetail, "RecentWorldDetail", changed);
        CompareImage(previous.RecentWorldIcon, next.RecentWorldIcon, "RecentWorldIconRef", changed, ref imageRefChanged);
        Compare(previous.UseDarkText, next.UseDarkText, "UseDarkText", changed);
        Compare(previous.ReduceMotion, next.ReduceMotion, "ReduceMotion", changed);
        return changed.Count == 0;
    }

    private static void Compare<T>(T previous, T next, string name, List<string> changed)
    {
        if (!EqualityComparer<T>.Default.Equals(previous, next)) changed.Add(name);
    }

    private static void CompareImage(ImageSource? previous, ImageSource? next, string name,
        List<string> changed, ref bool imageRefChanged)
    {
        if (!ReferenceEquals(previous, next))
        {
            imageRefChanged = true;
            changed.Add(name);
        }
    }

    private static long PercentileTicks(List<long> values, double percentile)
    {
        if (values.Count == 0) return 0;
        List<long> sorted = new(values);
        sorted.Sort();
        int index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private static double PercentileValues(List<double> values, double percentile)
    {
        if (values.Count == 0) return 0;
        List<double> sorted = new(values);
        sorted.Sort();
        int index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private static double ToMilliseconds(long stopwatchTicks) =>
        stopwatchTicks * 1000d / Stopwatch.Frequency;

    private static double ToMilliseconds(double stopwatchTicks) =>
        stopwatchTicks * 1000d / Stopwatch.Frequency;

    internal sealed class PaletteScope : IDisposable
    {
        internal static readonly PaletteScope Disabled = new(0, active: false);
        private readonly long _started;
        private readonly bool _active;
        private bool _hit;

        internal PaletteScope(long started, bool active = true)
        {
            _started = started;
            _active = active;
        }

        internal void MarkHit()
        {
            if (_active) _hit = true;
        }

        public void Dispose()
        {
            if (_active) OnPalette(_hit, Stopwatch.GetTimestamp() - _started);
        }
    }
}
