namespace PCLPlus.Core.Diagnostics;

/// <summary>内核日志级别。所有面向用户的文案均为简体中文，异常细节只进入调试级别。</summary>
public enum PlusLogLevel
{
    Debug,
    Info,
    Success,
    Warning,
    Error
}

/// <summary>一条内核日志。UI 层订阅 <see cref="PlusLog.Emitted"/> 后转写到启动器原生日志。</summary>
public sealed record PlusLogEntry(DateTimeOffset Time, PlusLogLevel Level, string Category, string Message)
{
    public string Display
    {
        get
        {
            string tag = Level switch
            {
                PlusLogLevel.Debug => "调试",
                PlusLogLevel.Success => "成功",
                PlusLogLevel.Warning => "警告",
                PlusLogLevel.Error => "错误",
                _ => "信息"
            };
            return $"[{Time:HH:mm:ss}] [{tag}] [{Category}] {Message}";
        }
    }
}

/// <summary>
/// 内核统一日志出口：事件式广播，不依赖任何 UI 类型。
/// 详细日志开关由设置项控制，关闭时 Debug 级别直接丢弃。
/// </summary>
public static class PlusLog
{
    private const int BufferLimit = 400;

    private static readonly object Gate = new();
    private static readonly List<PlusLogEntry> Buffer = [];

    /// <summary>详细日志开关，默认关闭，避免刷屏。</summary>
    public static bool Verbose { get; set; }

    public static event Action<PlusLogEntry>? Emitted;

    public static void Write(PlusLogLevel level, string category, string message)
    {
        if (level == PlusLogLevel.Debug && !Verbose) return;

        PlusLogEntry entry = new(DateTimeOffset.Now, level, category, message);
        lock (Gate)
        {
            Buffer.Add(entry);
            if (Buffer.Count > BufferLimit) Buffer.RemoveAt(0);
        }

        Emitted?.Invoke(entry);
    }

    public static void Debug(string category, string message) => Write(PlusLogLevel.Debug, category, message);
    public static void Info(string category, string message) => Write(PlusLogLevel.Info, category, message);
    public static void Success(string category, string message) => Write(PlusLogLevel.Success, category, message);
    public static void Warning(string category, string message) => Write(PlusLogLevel.Warning, category, message);
    public static void Error(string category, string message) => Write(PlusLogLevel.Error, category, message);

    /// <summary>取最近的日志快照，供诊断面板展示。</summary>
    public static IReadOnlyList<PlusLogEntry> Recent()
    {
        lock (Gate) return Buffer.ToArray();
    }
}
