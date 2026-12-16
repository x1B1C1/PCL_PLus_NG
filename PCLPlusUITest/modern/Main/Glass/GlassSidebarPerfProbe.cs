// SPDX-License-Identifier: MPL-2.0
// 涓存椂鎬ц兘鎺㈤拡锛氫粎鍦?SidebarPerfProbe=true 鏃剁紪璇戯紝涓旈渶瑕?PCL_SIDEBAR_PERF 鐜鍙橀噺鎵嶅惎鐢ㄣ€?
#if SIDEBAR_PERF_PROBE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// 鍖呰９鐩爣鍏冪礌锛岀粺璁″叾 Measure/Arrange 璋冪敤娆℃暟涓庤€楁椂銆備粎鐢ㄤ簬涓存椂娴嬮噺銆?/// </summary>
internal sealed class PerfProbeDecorator : Decorator
{
    public PerfProbeDecorator(string label, FrameworkElement child)
    {
        Label = label;
        Child = child;
    }

    public string Label { get; }

    protected override Size MeasureOverride(Size constraint)
    {
        GlassSidebarPerfProbe.BeginMeasure(Label);
        Size size = base.MeasureOverride(constraint);
        GlassSidebarPerfProbe.EndMeasure(Label);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        GlassSidebarPerfProbe.BeginArrange(Label);
        Size size = base.ArrangeOverride(arrangeSize);
        GlassSidebarPerfProbe.EndArrange(Label);
        return size;
    }
}

internal static class GlassSidebarPerfProbe
{
    private sealed class Counters
    {
        public long Measure;
        public long Arrange;
        public long MeasureTicks;
        public long ArrangeTicks;
    }

    private static readonly Dictionary<string, Counters> Counts = new(StringComparer.Ordinal);
    private static readonly Stopwatch Clock = new();
    private static readonly List<double> FrameTimes = new();
    private static readonly List<double> MeasureTimes = new();
    private static readonly List<double> ArrangeTimes = new();
    private static readonly List<double> Widths = new();

    private static GlassLauncherView? _view;
    private static FrameworkElement? _navigation;
    private static string _scenario = "";
    private static string _outputDirectory = "";
    private static StreamWriter? _writer;
    private static DispatcherTimer? _actionTimer;
    private static long _startTimestamp;
    private static long _lastFrameTimestamp;
    private static long _lastMeasure;
    private static long _lastArrange;
    private static long _lastMeasureTicks;
    private static long _lastArrangeTicks;
    private static int _frame;
    private static bool _recording;
    private static bool _didExpand;
    private static bool _didCollapse;
    private static bool _didExpand2;
    private static bool _didCollapse2;
    private static int _rapidToggles;
    private static int _bodySizeChanges;
    private static int _bodyFrameSizeChanges;
    private static long _lastRegionCalls;
    private static long _lastRegionTicks;

    public static void Attach(GlassLauncherView view, FrameworkElement navigation, FrameworkElement body, FrameworkElement bodyFrame)
    {
        string scenario = Environment.GetEnvironmentVariable("PCL_SIDEBAR_PERF") ?? "";
        if (string.IsNullOrWhiteSpace(scenario)) return;

        _scenario = scenario.Trim().ToLowerInvariant();
        _view = view;
        _navigation = navigation;
        _outputDirectory = Environment.GetEnvironmentVariable("PCL_PERF_OUT") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Path.GetTempPath(), "pcl_sidebar_perf");
        Directory.CreateDirectory(_outputDirectory);

        Wrap("NavigationSurface", navigation);
        Wrap("BodyPresentation", body);
        Wrap("BodyFrame", bodyFrame);
        body.SizeChanged += (_, _) =>
        {
            _bodySizeChanges++;
            if (_bodySizeChanges == 1) Trace($"first size change BodyPresentation {body.ActualWidth:F1}x{body.ActualHeight:F1}");
        };
        bodyFrame.SizeChanged += (_, _) =>
        {
            _bodyFrameSizeChanges++;
            if (_bodyFrameSizeChanges == 1) Trace($"first size change BodyFrame {bodyFrame.ActualWidth:F1}x{bodyFrame.ActualHeight:F1}");
        };

        view.Loaded += (_, _) =>
        {
            var delay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(3500) };
            delay.Tick += (_, _) =>
            {
                delay.Stop();
                StartScenario();
            };
            delay.Start();
        };
    }

    private static void Wrap(string label, FrameworkElement element)
    {
        if (element.Parent is not Panel parent)
        {
            File.AppendAllText(Path.Combine(_outputDirectory, "probe-error.log"),
                $"{DateTime.Now:O} {label} parent is {element.Parent?.GetType().Name ?? "null"}{Environment.NewLine}");
            return;
        }

        int index = parent.Children.IndexOf(element);
        if (index < 0) return;

        parent.Children.RemoveAt(index);
        var wrapper = new PerfProbeDecorator(label, element)
        {
            HorizontalAlignment = element.HorizontalAlignment,
            VerticalAlignment = element.VerticalAlignment,
            Margin = element.Margin
        };
        element.Margin = new Thickness(0);
        Panel.SetZIndex(wrapper, Panel.GetZIndex(element));
        Grid.SetColumn(wrapper, Grid.GetColumn(element));
        Grid.SetRow(wrapper, Grid.GetRow(element));
        Grid.SetColumnSpan(wrapper, Grid.GetColumnSpan(element));
        Grid.SetRowSpan(wrapper, Grid.GetRowSpan(element));
        parent.Children.Insert(index, wrapper);
        Counts[label] = new Counters();
        File.AppendAllText(Path.Combine(_outputDirectory, "probe-trace.log"),
            $"{DateTime.Now:O} wrap {label} parent={parent.GetType().Name} index={index} child={element.GetType().Name}{Environment.NewLine}");
    }

    private static void StartScenario()
    {
        if (_view == null || _navigation == null) return;
        foreach (Counters counters in Counts.Values)
        {
            counters.Measure = counters.Arrange = 0;
            counters.MeasureTicks = counters.ArrangeTicks = 0;
        }
        _view.SetRailExpanded(false, immediate: true);
        _bodySizeChanges = 0;
        _bodyFrameSizeChanges = 0;
        GlassWindowRegionProbe.Reset();
        _lastRegionCalls = 0;
        _lastRegionTicks = 0;
        Clock.Restart();
        _startTimestamp = Stopwatch.GetTimestamp();
        _lastFrameTimestamp = _startTimestamp;
        _lastMeasure = _lastArrange = _lastMeasureTicks = _lastArrangeTicks = 0;
        _frame = 0;
        _recording = true;

        string file = Path.Combine(_outputDirectory, $"sidebar_{_scenario}.csv");
        _writer = new StreamWriter(file, false, new System.Text.UTF8Encoding(false)) { AutoFlush = false };
        _writer.WriteLine("frame,elapsed_ms,width,measure_total,arrange_total,d_measure,d_arrange,measure_ms,arrange_ms,frame_ms,long_frame,nav_measure,nav_arrange,body_measure,body_arrange,frame_measure,frame_arrange,body_size,bodyframe_size,region_calls,region_ms,region_max_ms");

        CompositionTarget.Rendering += OnRendering;
        _actionTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _actionTimer.Tick += (_, _) => OnActionTick();
        _actionTimer.Start();
    }

    private static void OnActionTick()
    {
        if (!_recording) return;
        double elapsed = Clock.Elapsed.TotalMilliseconds;
        switch (_scenario)
        {
            case "normal":
                if (!_didExpand && elapsed >= 1500) { _didExpand = true; Toggle(); }
                if (!_didCollapse && elapsed >= 4500) { _didCollapse = true; Toggle(); }
                if (!_didExpand2 && elapsed >= 7500) { _didExpand2 = true; Toggle(); }
                if (!_didCollapse2 && elapsed >= 10500) { _didCollapse2 = true; Toggle(); }
                if (elapsed >= 12500) Stop();
                break;
            case "hold60":
                if (elapsed >= 60000) Stop();
                break;
            case "rapid":
                if (elapsed >= 1500 && _rapidToggles < 8 && elapsed >= 1500 + _rapidToggles * 300)
                {
                    _rapidToggles++;
                    Toggle();
                }
                if (elapsed >= 5200) Stop();
                break;
            default:
                if (elapsed >= 3000) Stop();
                break;
        }
    }

    private static void Toggle()
    {
        if (_view == null) return;
        _view.SetRailExpanded(!_view.IsRailExpanded);
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        if (!_recording || _writer == null || _navigation == null) return;
        long now = Stopwatch.GetTimestamp();
        double frameMs = (now - _lastFrameTimestamp) * 1000.0 / Stopwatch.Frequency;
        _lastFrameTimestamp = now;

        long measure = TotalMeasure();
        long arrange = TotalArrange();
        long measureTicks = TotalMeasureTicks();
        long arrangeTicks = TotalArrangeTicks();
        double width = double.IsNaN(_navigation.Width) ? _navigation.ActualWidth : _navigation.Width;

        _frame++;
        double elapsed = (now - _startTimestamp) * 1000.0 / Stopwatch.Frequency;
        double measureMs = (measureTicks - _lastMeasureTicks) * 1000.0 / Stopwatch.Frequency;
        double arrangeMs = (arrangeTicks - _lastArrangeTicks) * 1000.0 / Stopwatch.Frequency;
        long dMeasure = measure - _lastMeasure;
        long dArrange = arrange - _lastArrange;
        _lastMeasure = measure;
        _lastArrange = arrange;
        _lastMeasureTicks = measureTicks;
        _lastArrangeTicks = arrangeTicks;

        FrameTimes.Add(frameMs);
        MeasureTimes.Add(measureMs);
        ArrangeTimes.Add(arrangeMs);
        Widths.Add(width);

        var windowRegion = GlassWindowRegionProbe.Snapshot();
        _writer.WriteLine(string.Join(',',
            _frame.ToString(CultureInfo.InvariantCulture),
            elapsed.ToString("F3", CultureInfo.InvariantCulture),
            width.ToString("F3", CultureInfo.InvariantCulture),
            measure.ToString(CultureInfo.InvariantCulture),
            arrange.ToString(CultureInfo.InvariantCulture),
            dMeasure.ToString(CultureInfo.InvariantCulture),
            dArrange.ToString(CultureInfo.InvariantCulture),
            measureMs.ToString("F4", CultureInfo.InvariantCulture),
            arrangeMs.ToString("F4", CultureInfo.InvariantCulture),
            frameMs.ToString("F3", CultureInfo.InvariantCulture),
            frameMs > 20 ? "1" : "0",
            Value("NavigationSurface", c => c.Measure).ToString(CultureInfo.InvariantCulture),
            Value("NavigationSurface", c => c.Arrange).ToString(CultureInfo.InvariantCulture),
            Value("BodyPresentation", c => c.Measure).ToString(CultureInfo.InvariantCulture),
            Value("BodyPresentation", c => c.Arrange).ToString(CultureInfo.InvariantCulture),
            Value("BodyFrame", c => c.Measure).ToString(CultureInfo.InvariantCulture),
            Value("BodyFrame", c => c.Arrange).ToString(CultureInfo.InvariantCulture),
            _bodySizeChanges.ToString(CultureInfo.InvariantCulture),
            _bodyFrameSizeChanges.ToString(CultureInfo.InvariantCulture),
            (windowRegion.Calls - _lastRegionCalls).ToString(CultureInfo.InvariantCulture),
            ((windowRegion.Ticks - _lastRegionTicks) * 1000.0 / Stopwatch.Frequency)
                .ToString("F4", CultureInfo.InvariantCulture),
            windowRegion.MaxMs.ToString("F4", CultureInfo.InvariantCulture)));

        _lastRegionCalls = windowRegion.Calls;
        _lastRegionTicks = windowRegion.Ticks;
        if (_frame % 30 == 0) _writer.Flush();
    }

    public static void BeginMeasure(string label)
    {
        if (!Counts.TryGetValue(label, out Counters? counters)) return;
        counters.Measure++;
        counters.MeasureTicks -= Stopwatch.GetTimestamp();
        if (counters.Measure == 1) Trace($"first measure {label}");
    }

    public static void EndMeasure(string label)
    {
        if (Counts.TryGetValue(label, out Counters? counters)) counters.MeasureTicks += Stopwatch.GetTimestamp();
    }

    public static void BeginArrange(string label)
    {
        if (!Counts.TryGetValue(label, out Counters? counters)) return;
        counters.Arrange++;
        counters.ArrangeTicks -= Stopwatch.GetTimestamp();
        if (counters.Arrange == 1) Trace($"first arrange {label}");
    }

    public static void EndArrange(string label)
    {
        if (Counts.TryGetValue(label, out Counters? counters)) counters.ArrangeTicks += Stopwatch.GetTimestamp();
    }

    private static void Trace(string message)
    {
        if (_outputDirectory.Length == 0) return;
        File.AppendAllText(Path.Combine(_outputDirectory, "probe-events.log"),
            $"{DateTime.Now:O} {message}{Environment.NewLine}");
    }

    private static long TotalMeasure() => Counts.Values.Sum(c => c.Measure);
    private static long TotalArrange() => Counts.Values.Sum(c => c.Arrange);
    private static long TotalMeasureTicks() => Counts.Values.Sum(c => c.MeasureTicks);
    private static long TotalArrangeTicks() => Counts.Values.Sum(c => c.ArrangeTicks);
    private static long Value(string label, Func<Counters, long> selector) =>
        Counts.TryGetValue(label, out Counters? counters) ? selector(counters) : 0;

    private static void Stop()
    {
        if (!_recording) return;
        _recording = false;
        CompositionTarget.Rendering -= OnRendering;
        _actionTimer?.Stop();
        _writer?.Flush();
        _writer?.Dispose();
        _writer = null;

        if (FrameTimes.Count == 0) return;
        var sorted = FrameTimes.OrderBy(v => v).ToArray();
        double p95 = sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(sorted.Length * .95))];
        string summary = string.Join(Environment.NewLine,
            $"scenario={_scenario}",
            $"frames={FrameTimes.Count}",
            $"duration_ms={Clock.Elapsed.TotalMilliseconds:F1}",
            $"width_min={Widths.Min():F1}",
            $"width_max={Widths.Max():F1}",
            $"measure_total={TotalMeasure()}",
            $"arrange_total={TotalArrange()}",
            $"nav_measure_total={Value("NavigationSurface", c => c.Measure)}",
            $"nav_arrange_total={Value("NavigationSurface", c => c.Arrange)}",
            $"body_measure_total={Value("BodyPresentation", c => c.Measure)}",
            $"body_arrange_total={Value("BodyPresentation", c => c.Arrange)}",
            $"bodyframe_measure_total={Value("BodyFrame", c => c.Measure)}",
            $"bodyframe_arrange_total={Value("BodyFrame", c => c.Arrange)}",
            $"body_size_changes={_bodySizeChanges}",
            $"bodyframe_size_changes={_bodyFrameSizeChanges}",
            $"measure_ms_total={MeasureTimes.Sum():F2}",
            $"arrange_ms_total={ArrangeTimes.Sum():F2}",
            $"frame_avg_ms={FrameTimes.Average():F2}",
            $"frame_p95_ms={p95:F2}",
            $"frame_max_ms={FrameTimes.Max():F2}",
            $"long_frames={FrameTimes.Count(v => v > 20)}",
            $"setwindowrgn_calls={GlassWindowRegionProbe.Snapshot().Calls}",
            $"setwindowrgn_ms_total={GlassWindowRegionProbe.Snapshot().Ticks * 1000.0 / Stopwatch.Frequency:F2}",
            $"setwindowrgn_ms_max={GlassWindowRegionProbe.Snapshot().MaxMs:F2}");
        File.WriteAllText(Path.Combine(_outputDirectory, $"sidebar_{_scenario}.summary.txt"), summary);
        Console.WriteLine("[SIDEBAR-PERF] " + summary.Replace(Environment.NewLine, " | "));
    }
}
#endif

