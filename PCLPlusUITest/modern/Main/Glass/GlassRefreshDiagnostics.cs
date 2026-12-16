// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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

    // Stage4: substep timings. Keys are (stage, reason), so the same stage can be
    // compared between Fallback and explicit event reasons without changing flow.
    private static readonly Dictionary<(string Stage, RefreshReason Reason), SubstepAggregate> Substeps = new();
    private static StreamWriter? _substepWriter;
    private static int _substepRowsSinceFlush;
    private static RefreshReason _currentReasons;

    // Stage4b: cache-decision and invalidation counters. These are intentionally
    // separate from Substeps: a hit has no SetRegions timer, so timing alone cannot
    // tell whether an early return was profitable.
    private static readonly Dictionary<(RefreshReason Reason, bool Hit), long> RegionCache = new();
    private static readonly Dictionary<(RefreshReason Reason, bool Hit), long> WallpaperCache = new();
    private static long _regionRailHits;
    private static long _regionRailMisses;
    private static long _regionEpochChanges;
    private static long _wallpaperForcedWallpaper;
    private static long _wallpaperForcedDpi;
    private static long _wallpaperForcedWindow;
    private static long _wallpaperForcedOther;
    private static long _fallbackTicks;
    private static long _fallbackFullRefreshes;
    private static long _fallbackSuppressed;
    private static long _faultDroppedRequests;
    private static readonly ThreadLocal<List<SubstepScope>> ScopeStack = new(() => new List<SubstepScope>(16));
    private static readonly long TaskLongFrameTicks = (long)(Stopwatch.Frequency * 0.032);
    private static long _taskFrameWatchStarted;
    private static long _taskFrameLast;
    private static long _taskLongStart;
    private static long _taskLongEnd;
    private static int _taskLongFrames;
    private static long _taskLongTotalTicks;
    private static long _taskLongMaxTicks;
    private static int _taskLongRunCount;
    private static int _taskLongRunFrames;
    private static long _taskLongRunMaxTicks;
    private static StreamWriter? _taskFrameWriter;

    internal static bool IsEnabled => Enabled;
    internal static RefreshReason CurrentReasons => _currentReasons;

    static GlassRefreshDiagnostics()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    /// <summary>Writes the periodic summaries on a graceful shutdown.</summary>
    internal static void Flush()
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                CompleteTaskLongRun();
                _taskFrameWriter?.Flush();
                WriteSummary();
            }
        }
        catch
        {
        }
    }

    /// <summary>Starts observing frame gaps while the task manager page is visible.</summary>
    internal static void BeginTaskFrameWatch()
    {
        if (!Enabled) return;
        lock (Gate)
        {
            CompleteTaskLongRun();
            _taskFrameWatchStarted = Stopwatch.GetTimestamp();
            _taskFrameLast = 0;
            _taskLongStart = _taskLongEnd = 0;
            _taskLongFrames = 0;
            _taskLongTotalTicks = 0;
            _taskLongMaxTicks = 0;
        }
    }

    /// <summary>Records one rendering frame. Consecutive gaps over 32 ms form a run.</summary>
    internal static void RecordTaskFrame()
    {
        if (!Enabled) return;
        long now = Stopwatch.GetTimestamp();
        lock (Gate)
        {
            if (_taskFrameLast == 0)
            {
                _taskFrameLast = now;
                if (_taskFrameWatchStarted == 0) _taskFrameWatchStarted = now;
                return;
            }
            long elapsed = now - _taskFrameLast;
            _taskFrameLast = now;
            if (elapsed > TaskLongFrameTicks)
            {
                if (_taskLongFrames == 0)
                {
                    _taskLongStart = now - elapsed;
                    _taskLongEnd = now;
                }
                _taskLongFrames++;
                _taskLongTotalTicks += elapsed;
                _taskLongMaxTicks = Math.Max(_taskLongMaxTicks, elapsed);
                _taskLongEnd = now;
            }
            else if (_taskLongFrames > 0)
            {
                CompleteTaskLongRun();
            }
        }
    }

    /// <summary>Stops observing and closes the task-frame CSV for this page visit.</summary>
    internal static void EndTaskFrameWatch()
    {
        if (!Enabled) return;
        lock (Gate)
        {
            CompleteTaskLongRun();
            _taskFrameLast = 0;
            _taskFrameWatchStarted = 0;
            _taskFrameWriter?.Flush();
            _taskFrameWriter?.Dispose();
            _taskFrameWriter = null;
        }
    }

    private static void CompleteTaskLongRun()
    {
        if (_taskLongFrames == 0) return;
        _taskLongRunCount++;
        _taskLongRunFrames += _taskLongFrames;
        _taskLongRunMaxTicks = Math.Max(_taskLongRunMaxTicks, _taskLongMaxTicks);
        try
        {
            StreamWriter writer = EnsureTaskFrameWriter();
            double start = ToMilliseconds(_taskLongStart - _taskFrameWatchStarted);
            double end = ToMilliseconds(_taskLongEnd - _taskFrameWatchStarted);
            writer.WriteLine(string.Join(",", new[]
            {
                _taskLongRunCount.ToString(CultureInfo.InvariantCulture),
                _taskLongFrames.ToString(CultureInfo.InvariantCulture),
                start.ToString("F3", CultureInfo.InvariantCulture),
                end.ToString("F3", CultureInfo.InvariantCulture),
                (end - start).ToString("F3", CultureInfo.InvariantCulture),
                ToMilliseconds(_taskLongTotalTicks).ToString("F3", CultureInfo.InvariantCulture),
                ToMilliseconds(_taskLongMaxTicks).ToString("F3", CultureInfo.InvariantCulture),
                ToMilliseconds(_taskLongFrames == 0 ? 0 : _taskLongTotalTicks / _taskLongFrames)
                    .ToString("F3", CultureInfo.InvariantCulture)
            }));
            writer.Flush();
        }
        catch
        {
        }
        _taskLongStart = _taskLongEnd = 0;
        _taskLongFrames = 0;
        _taskLongTotalTicks = 0;
        _taskLongMaxTicks = 0;
    }

    private static StreamWriter EnsureTaskFrameWriter()
    {
        if (_taskFrameWriter is not null) return _taskFrameWriter;
        Directory.CreateDirectory(Folder);
        string path = Path.Combine(Folder, "task_frame_diag.csv");
        FileInfo info = new(path);
        _taskFrameWriter = new StreamWriter(path, append: true, new UTF8Encoding(false));
        if (info.Length == 0)
            _taskFrameWriter.WriteLine("run,frames,start_ms,end_ms,span_ms,total_ms,max_ms,avg_ms");
        return _taskFrameWriter;
    }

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
                RecordSubstep("BuildState", reasons, buildTicks);
                RecordSubstep("SetState", reasons, setStateTicks);
                RecordSubstep("RefreshTotal", reasons, totalTicks);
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

    internal static void BeginRefresh(RefreshReason reasons)
    {
        if (!Enabled) return;
        _currentReasons = reasons;
        ScopeStack.Value!.Clear();
    }

    internal static void EndRefresh()
    {
        if (!Enabled) return;
        _currentReasons = RefreshReason.None;
        ScopeStack.Value!.Clear();
    }

    internal static SubstepScope BeginSubstep(string stage, RefreshReason reasons)
    {
        if (!Enabled || reasons == RefreshReason.None) return SubstepScope.Disabled;
        List<SubstepScope> stack = ScopeStack.Value!;
        SubstepScope? parent = stack.Count == 0 ? null : stack[^1];
        var scope = new SubstepScope(stage, reasons, parent, Stopwatch.GetTimestamp());
        stack.Add(scope);
        return scope;
    }

    private static void RecordSubstep(string stage, RefreshReason reasons, long ticks)
    {
        if (!Enabled || reasons == RefreshReason.None || ticks <= 0) return;
        try
        {
            lock (Gate)
            {
                long now = Stopwatch.GetTimestamp();
                foreach (RefreshReason reason in Split(reasons))
                {
                    var key = (stage, reason);
                    if (!Substeps.TryGetValue(key, out SubstepAggregate? aggregate))
                    {
                        aggregate = new SubstepAggregate();
                        Substeps[key] = aggregate;
                    }
                    aggregate.Add(ticks);
                    WriteSubstepRow(now, stage, reason, ticks);
                }
            }
        }
        catch
        {
            // Diagnostics must never break the launcher.
        }
    }

    private static void WriteSubstepRow(long ts, string stage, RefreshReason reason, long ticks)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (_substepWriter is null)
            {
                string path = Path.Combine(Folder, "refresh_substeps.csv");
                FileInfo info = new(path);
                if (info.Exists && info.Length > MaxCsvBytes) return;
                _substepWriter = new StreamWriter(path, append: true, new UTF8Encoding(false));
                if (info.Length == 0)
                    _substepWriter.WriteLine("ts_ms,stage,reason,elapsed_ms");
            }
            _substepWriter.WriteLine(string.Join(",",
                ToMilliseconds(ts).ToString("F3", CultureInfo.InvariantCulture),
                stage,
                reason.ToString(),
                ToMilliseconds(ticks).ToString("F4", CultureInfo.InvariantCulture)));
            if (++_substepRowsSinceFlush >= 64)
            {
                _substepWriter.Flush();
                _substepRowsSinceFlush = 0;
            }
        }
        catch
        {
        }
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

    internal static void RecordFallbackTick(bool fullRefresh)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                _fallbackTicks++;
                if (fullRefresh) _fallbackFullRefreshes++;
                else _fallbackSuppressed++;
            }
        }
        catch
        {
        }
    }

    internal static void RecordFaultDrop(RefreshReason reasons)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate) _faultDroppedRequests++;
        }
        catch
        {
        }
    }

    internal static void RecordRegionsDecision(bool hit, bool railAnimating)
    {
        if (!Enabled) return;
        if (_currentReasons == RefreshReason.None) return;
        try
        {
            lock (Gate)
            {
                RefreshReason reason = _currentReasons;
                var key = (reason, hit);
                RegionCache[key] = RegionCache.TryGetValue(key, out long count) ? count + 1 : 1;
                if (railAnimating)
                {
                    if (hit) _regionRailHits++; else _regionRailMisses++;
                }
            }
        }
        catch
        {
        }
    }

    internal static void RecordRegionEpochChange()
    {
        if (!Enabled) return;
        try
        {
            lock (Gate) _regionEpochChanges++;
        }
        catch
        {
        }
    }

    internal static void RecordWallpaperDecision(bool hit)
    {
        if (!Enabled) return;
        if (_currentReasons == RefreshReason.None) return;
        try
        {
            lock (Gate)
            {
                RefreshReason reason = _currentReasons;
                var key = (reason, hit);
                WallpaperCache[key] = WallpaperCache.TryGetValue(key, out long count) ? count + 1 : 1;
            }
        }
        catch
        {
        }
    }

    internal static void RecordWallpaperForced(string cause)
    {
        if (!Enabled) return;
        if (_currentReasons == RefreshReason.None) return;
        try
        {
            lock (Gate)
            {
                if (cause == "wallpaper") _wallpaperForcedWallpaper++;
                else if (cause == "dpi") _wallpaperForcedDpi++;
                else if (cause == "window") _wallpaperForcedWindow++;
                else _wallpaperForcedOther++;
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
        text.AppendLine("fallback_ticks=" + _fallbackTicks);
        text.AppendLine("fallback_full_refreshes=" + _fallbackFullRefreshes);
        text.AppendLine("fallback_suppressed=" + _fallbackSuppressed);
        text.AppendLine("fault_dropped_requests=" + _faultDroppedRequests);
        text.AppendLine("task_frame_long_runs=" + _taskLongRunCount);
        text.AppendLine("task_frame_long_frames=" + _taskLongRunFrames);
        text.AppendLine("task_frame_long_max_ms=" + ToMilliseconds(_taskLongRunMaxTicks).ToString("F4", CultureInfo.InvariantCulture));
        text.AppendLine("top_changed_fields:");
        foreach (KeyValuePair<string, long> pair in SortChangedFields())
            text.AppendLine(pair.Key + "=" + pair.Value);
        File.WriteAllText(Path.Combine(Folder, "refresh_diag_summary.txt"), text.ToString(), new UTF8Encoding(false));
        WriteFallbackSummary();
        WriteSubstepSummary();
    }

    private static void WriteSubstepSummary()
    {
        StringBuilder text = new();
        text.AppendLine("stage,reason,count,avg_ms,p95_ms,max_ms,total_ms");

        List<KeyValuePair<(string Stage, RefreshReason Reason), SubstepAggregate>> rows = new(Substeps);
        rows.Sort((left, right) =>
        {
            int stage = string.CompareOrdinal(left.Key.Stage, right.Key.Stage);
            return stage != 0 ? stage : left.Key.Reason.CompareTo(right.Key.Reason);
        });

        foreach (KeyValuePair<(string Stage, RefreshReason Reason), SubstepAggregate> pair in rows)
        {
            SubstepAggregate value = pair.Value;
            text.AppendLine(string.Join(",",
                pair.Key.Stage,
                pair.Key.Reason.ToString(),
                value.Count.ToString(CultureInfo.InvariantCulture),
                ToMilliseconds(value.Count == 0 ? 0 : value.TotalTicks / value.Count).ToString("F4", CultureInfo.InvariantCulture),
                ToMilliseconds(PercentileTicks(value.Samples, 0.95)).ToString("F4", CultureInfo.InvariantCulture),
                ToMilliseconds(value.MaxTicks).ToString("F4", CultureInfo.InvariantCulture),
                ToMilliseconds(value.TotalTicks).ToString("F4", CultureInfo.InvariantCulture)));
        }

        text.AppendLine();
        text.AppendLine("fallback_only:");
        text.AppendLine("stage,count,avg_ms,p95_ms,max_ms,total_ms");
        foreach (KeyValuePair<(string Stage, RefreshReason Reason), SubstepAggregate> pair in rows)
        {
            if (pair.Key.Reason != RefreshReason.Fallback) continue;
            SubstepAggregate value = pair.Value;
            text.AppendLine(string.Join(",",
                pair.Key.Stage,
                value.Count.ToString(CultureInfo.InvariantCulture),
                ToMilliseconds(value.Count == 0 ? 0 : value.TotalTicks / value.Count).ToString("F4", CultureInfo.InvariantCulture),
                ToMilliseconds(PercentileTicks(value.Samples, 0.95)).ToString("F4", CultureInfo.InvariantCulture),
                ToMilliseconds(value.MaxTicks).ToString("F4", CultureInfo.InvariantCulture),
                ToMilliseconds(value.TotalTicks).ToString("F4", CultureInfo.InvariantCulture)));
        }

        if (_substepWriter is not null)
        {
            _substepWriter.Flush();
            _substepRowsSinceFlush = 0;
        }
        AppendCacheSummary(text);
        File.WriteAllText(Path.Combine(Folder, "refresh_substeps_summary.txt"), text.ToString(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Folder, "refresh_cache_summary.txt"), BuildCacheSummary(), new UTF8Encoding(false));
    }

    private static void AppendCacheSummary(StringBuilder text)
    {
        text.AppendLine();
        text.AppendLine("cache_decisions:");
        text.AppendLine("kind,reason,hit,miss,hit_ratio");
        foreach (RefreshReason reason in Enum.GetValues<RefreshReason>())
        {
            if (reason == RefreshReason.None) continue;
            RegionCache.TryGetValue((reason, true), out long regionHit);
            RegionCache.TryGetValue((reason, false), out long regionMiss);
            WallpaperCache.TryGetValue((reason, true), out long wallpaperHit);
            WallpaperCache.TryGetValue((reason, false), out long wallpaperMiss);
            if (regionHit + regionMiss > 0)
                text.AppendLine($"regions,{reason},{regionHit},{regionMiss},{(regionHit + regionMiss == 0 ? 0 : regionHit / (double)(regionHit + regionMiss)):F4}");
            if (wallpaperHit + wallpaperMiss > 0)
                text.AppendLine($"wallpaper,{reason},{wallpaperHit},{wallpaperMiss},{(wallpaperHit + wallpaperMiss == 0 ? 0 : wallpaperHit / (double)(wallpaperHit + wallpaperMiss)):F4}");
        }
        text.AppendLine("rails:");
        text.AppendLine($"regions_rail_hits={_regionRailHits}");
        text.AppendLine($"regions_rail_misses={_regionRailMisses}");
        text.AppendLine($"regions_epoch_changes={_regionEpochChanges}");
        text.AppendLine("forced_invalidations:");
        text.AppendLine($"wallpaper={_wallpaperForcedWallpaper}");
        text.AppendLine($"dpi={_wallpaperForcedDpi}");
        text.AppendLine($"window={_wallpaperForcedWindow}");
        text.AppendLine($"other={_wallpaperForcedOther}");
    }

    private static string BuildCacheSummary()
    {
        StringBuilder text = new();
        text.AppendLine("region_cache:");
        text.AppendLine("reason,hit,miss,hit_ratio");
        foreach (RefreshReason reason in Enum.GetValues<RefreshReason>())
        {
            if (reason == RefreshReason.None) continue;
            RegionCache.TryGetValue((reason, true), out long hit);
            RegionCache.TryGetValue((reason, false), out long miss);
            if (hit + miss == 0) continue;
            text.AppendLine($"{reason},{hit},{miss},{(hit / (double)(hit + miss)):F4}");
        }
        text.AppendLine("wallpaper_cache:");
        text.AppendLine("reason,hit,miss,hit_ratio");
        foreach (RefreshReason reason in Enum.GetValues<RefreshReason>())
        {
            if (reason == RefreshReason.None) continue;
            WallpaperCache.TryGetValue((reason, true), out long hit);
            WallpaperCache.TryGetValue((reason, false), out long miss);
            if (hit + miss == 0) continue;
            text.AppendLine($"{reason},{hit},{miss},{(hit / (double)(hit + miss)):F4}");
        }
        text.AppendLine($"regions_rail_hits={_regionRailHits}");
        text.AppendLine($"regions_rail_misses={_regionRailMisses}");
        text.AppendLine($"regions_epoch_changes={_regionEpochChanges}");
        text.AppendLine($"wallpaper_forced_wallpaper={_wallpaperForcedWallpaper}");
        text.AppendLine($"wallpaper_forced_dpi={_wallpaperForcedDpi}");
        text.AppendLine($"wallpaper_forced_window={_wallpaperForcedWindow}");
        text.AppendLine($"wallpaper_forced_other={_wallpaperForcedOther}");
        return text.ToString();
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

    private sealed class SubstepAggregate
    {
        internal long Count;
        internal long TotalTicks;
        internal long MaxTicks;
        internal readonly List<long> Samples = new();

        internal void Add(long ticks)
        {
            Count++;
            TotalTicks += ticks;
            MaxTicks = Math.Max(MaxTicks, ticks);
            if (Samples.Count < 10000) Samples.Add(ticks);
        }
    }

    internal sealed class SubstepScope : IDisposable
    {
        internal static readonly SubstepScope Disabled = new("", RefreshReason.None, null, 0, active: false);

        private readonly string _stage;
        private readonly RefreshReason _reasons;
        private readonly SubstepScope? _parent;
        private readonly long _started;
        private readonly bool _active;
        private long _childTicks;
        private bool _disposed;

        private SubstepScope(string stage, RefreshReason reasons, SubstepScope? parent, long started, bool active = true)
        {
            _stage = stage;
            _reasons = reasons;
            _parent = parent;
            _started = started;
            _active = active;
        }

        internal SubstepScope(string stage, RefreshReason reasons, SubstepScope? parent, long started)
            : this(stage, reasons, parent, started, active: true)
        {
        }

        internal void AddChild(long ticks)
        {
            if (_active) _childTicks += ticks;
        }

        public void Dispose()
        {
            if (!_active || _disposed) return;
            _disposed = true;
            List<SubstepScope> stack = ScopeStack.Value!;
            if (stack.Count > 0 && ReferenceEquals(stack[^1], this)) stack.RemoveAt(stack.Count - 1);
            long elapsed = Stopwatch.GetTimestamp() - _started;
            _parent?.AddChild(elapsed);
            RecordSubstep(_stage, _reasons, elapsed);
            // Exclusive time = this scope minus its direct children. The parent
            // still records raw elapsed time, so nested stages no longer double-count
            // when the summary is read.
            RecordSubstep(_stage + ".Exclusive", _reasons, Math.Max(0, elapsed - _childTicks));
        }
    }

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
