// SPDX-License-Identifier: MPL-2.0
// 临时性能探针：仅在 SidebarPerfProbe=true 时编译，用于统计 SetWindowRgn 的调用与耗时。

#if SIDEBAR_PERF_PROBE
using System.Diagnostics;

namespace PCLLF.Wpf.Glass;

/// <summary>记录窗口区域应用耗时；默认构建中不存在。</summary>
public static class GlassWindowRegionProbe {
    private static long _calls;
    private static long _ticks;
    private static double _maxMs;

    public static void Reset() {
        _calls = 0;
        _ticks = 0;
        _maxMs = 0;
    }

    public static long Begin() => Stopwatch.GetTimestamp();

    public static void End(long startTimestamp) {
        long ticks = Stopwatch.GetTimestamp() - startTimestamp;
        _calls++;
        _ticks += ticks;
        double ms = ticks * 1000.0 / Stopwatch.Frequency;
        if (ms > _maxMs) _maxMs = ms;
    }

    public static (long Calls, long Ticks, double MaxMs) Snapshot() => (_calls, _ticks, _maxMs);
}
#endif
