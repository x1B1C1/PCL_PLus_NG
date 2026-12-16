using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PCLPlus.Bootstrap;

/// <summary>
/// PCL_Plus 自修复启动桩。
/// 根目录只保留本 exe，主程序与依赖放在同目录的 .pcl_cache 中。
///
/// 启动策略：
/// 1. 快路径：清单未变、所有文件长度正确、入口程序哈希正确 → 直接拉起，不分配控制台。
/// 2. 慢路径：并行校验全部文件；完好则记录状态后静默启动；有损坏才分配控制台，
///    以美化的进度界面串行补全，补完后再拉起主程序。
/// </summary>
internal static class Program
{
    private const string CacheFolderName = ".pcl_cache";
    private const string StateFileName = ".verified";
    private const string PayloadResource = "payload.zip";
    private const string ManifestResource = "payload.manifest.json";
    private const int FileAttributeHidden = 0x2;
    private const int CopyBufferSize = 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static string _root = string.Empty;
    private static string _cache = string.Empty;
    private static string _logPath = string.Empty;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            Fatal("启动器初始化失败：" + ex.Message);
            Log("FATAL " + ex);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var totalWatch = Stopwatch.StartNew();

        _root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _cache = Path.Combine(_root, CacheFolderName);
        _logPath = Path.Combine(Path.GetTempPath(), "PCL_Plus_Bootstrap.log");

        Directory.CreateDirectory(_cache);
        EnsureHidden(_cache);

        (PayloadManifest? manifest, string manifestHash) = LoadManifest();
        if (manifest == null || manifest.Files.Count == 0)
        {
            Fatal("启动器组件清单缺失，请重新下载完整的 PCL_Plus 压缩包。");
            return 2;
        }

        // 在线更新会把 .pcl_cache 里的主程序换成更高版本；此时不能再用旧载荷把它覆盖回去。
        if (ShouldSkipForNewerVersion(manifest))
        {
            Log("BYPASS-VERSION " + manifest.Version);
        }
        else if (!IsFastPathValid(manifest, manifestHash))
        {
            var verifyWatch = Stopwatch.StartNew();
            List<PayloadFile> broken = VerifyAll(manifest);
            verifyWatch.Stop();
            Log("VERIFY " + manifest.Files.Count + " files in " + verifyWatch.ElapsedMilliseconds + "ms, broken=" + broken.Count);

            if (broken.Count > 0)
            {
                if (!Repair(manifest, broken))
                {
                    return 3;
                }
            }

            WriteVerifiedState(manifestHash);
        }
        else
        {
            Log("FASTPATH " + manifest.Version);
        }

        string entry = Path.Combine(_cache, Normalize(manifest.Entry));
        if (!File.Exists(entry))
        {
            Fatal("主程序不存在，无法启动。请重新下载完整的 PCL_Plus 压缩包。");
            return 4;
        }

        totalWatch.Stop();
        Log("READY total=" + totalWatch.ElapsedMilliseconds + "ms");
        Launch(entry, args);
        return 0;
    }

    private static (PayloadManifest? Manifest, string Hash) LoadManifest()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ManifestResource);
        if (stream == null)
        {
            return (null, string.Empty);
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        PayloadManifest? manifest = JsonSerializer.Deserialize<PayloadManifest>(bytes, JsonOptions);
        return (manifest, hash);
    }

    private static bool ShouldSkipForNewerVersion(PayloadManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.ProductVersion))
        {
            return false;
        }

        string entry = Path.Combine(_cache, Normalize(manifest.Entry));
        if (!File.Exists(entry))
        {
            return false;
        }

        try
        {
            string? installed = FileVersionInfo.GetVersionInfo(entry).ProductVersion;
            if (!string.IsNullOrWhiteSpace(installed) &&
                !string.Equals(installed, manifest.ProductVersion, StringComparison.OrdinalIgnoreCase))
            {
                Log("BYPASS main product version " + installed + " != " + manifest.ProductVersion);
                return true;
            }
        }
        catch (Exception ex)
        {
            Log("BYPASS-CHECK-FAIL " + ex.Message);
        }

        return false;
    }

    /// <summary>
    /// 快路径：清单哈希一致，所有文件长度正确，入口程序哈希正确。
    /// 不读取全部文件内容，冷启动通常在几十毫秒内完成。
    /// </summary>
    private static bool IsFastPathValid(PayloadManifest manifest, string manifestHash)
    {
        string statePath = Path.Combine(_cache, StateFileName);
        if (!File.Exists(statePath))
        {
            return false;
        }

        try
        {
            VerifyState? state = JsonSerializer.Deserialize<VerifyState>(File.ReadAllText(statePath), JsonOptions);
            if (state == null || !string.Equals(state.ManifestHash, manifestHash, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        foreach (PayloadFile file in manifest.Files)
        {
            string path = Path.Combine(_cache, Normalize(file.Path));
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length != file.Length)
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        PayloadFile? entry = manifest.Files.FirstOrDefault(
            file => string.Equals(Normalize(file.Path), Normalize(manifest.Entry), StringComparison.OrdinalIgnoreCase));
        if (entry != null && !IsIntact(entry))
        {
            return false;
        }

        return true;
    }

    private static List<PayloadFile> VerifyAll(PayloadManifest manifest)
    {
        var broken = new ConcurrentDictionary<string, PayloadFile>(StringComparer.OrdinalIgnoreCase);
        int parallelism = Math.Clamp(Environment.ProcessorCount, 2, 6);

        Parallel.ForEach(
            manifest.Files,
            new ParallelOptions { MaxDegreeOfParallelism = parallelism },
            file =>
            {
                if (!IsIntact(file))
                {
                    broken[Normalize(file.Path)] = file;
                }
            });

        return manifest.Files.Where(file => broken.ContainsKey(Normalize(file.Path))).ToList();
    }

    private static bool IsIntact(PayloadFile file)
    {
        string path = Path.Combine(_cache, Normalize(file.Path));
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            if (new FileInfo(path).Length != file.Length)
            {
                return false;
            }

            return string.Equals(Sha256File(path), file.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Repair(PayloadManifest manifest, List<PayloadFile> broken)
    {
        AllocConsole();
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // 老控制台可能不支持 UTF-8，继续即可。
        }

        Console.Title = "PCL_Plus NG v1.0 Beta3(2f) · 自修复启动桩";

        TrySetConsoleSize();
        ClearConsole();
        DrawHeader(manifest);

        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("  [BOOTSTRAPPER] 检测到 " + broken.Count + " 个组件缺失或损坏");
        Console.ForegroundColor = ConsoleColor.Gray;
        Console.WriteLine("  [SELF-HEAL] 目标目录：./" + CacheFolderName + "/");
        Console.ResetColor();
        Console.WriteLine();

        // WinExe 从资源管理器/更新器启动时可能没有可用的控制台句柄。
        // 此时只保留顺序日志，不能让补全流程因读取光标位置而中断。
        int barRow = -1;
        int fileRow = -1;
        try
        {
            barRow = Console.CursorTop;
            Console.WriteLine();
            fileRow = Console.CursorTop;
            Console.WriteLine();
        }
        catch (IOException)
        {
            barRow = -1;
            fileRow = -1;
        }

        var watch = Stopwatch.StartNew();
        long written = 0;
        int done = 0;

        try
        {
            using Stream? payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource);
            if (payload == null)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("  [错误] 启动器未内置组件载荷，请重新下载完整的 PCL_Plus 压缩包。");
                Console.ResetColor();
                return WaitAndFail();
            }

            using var archive = new ZipArchive(payload, ZipArchiveMode.Read);

            foreach (PayloadFile file in broken)
            {
                string relative = Normalize(file.Path);
                if (fileRow >= 0) DrawFile(fileRow, relative);
                else Console.WriteLine("  → " + relative);

                string destination = Path.Combine(_cache, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                string temporary = destination + ".pcl_tmp";

                try
                {
                    ZipArchiveEntry entry = archive.GetEntry(relative)
                                            ?? archive.GetEntry(relative.Replace('/', '\\'))
                                            ?? throw new InvalidDataException("载荷中缺少 " + relative);

                    using (Stream source = entry.Open())
                    using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        source.CopyTo(target, CopyBufferSize);
                        target.Flush(true);
                    }

                    string actual = Sha256File(temporary);
                    if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(temporary);
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine("  [错误] " + relative + " 写入后哈希不匹配，已停止补全。");
                        Console.ResetColor();
                        Log("HASH-MISMATCH " + relative);
                        return WaitAndFail();
                    }

                    File.Move(temporary, destination, overwrite: true);
                    done++;
                    written += file.Length;
                    if (barRow >= 0) DrawProgress(barRow, done, broken.Count, written, watch);
                    Log("REPAIRED " + relative);

                    // 稍作停顿，避免一次性释放大量二进制触发安全软件启发式。
                    Thread.Sleep(60);
                }
                catch (UnauthorizedAccessException)
                {
                    TryDelete(temporary);
                    PrintQuarantine(relative);
                    return WaitAndFail();
                }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) is 5 or 32)
                {
                    TryDelete(temporary);
                    PrintQuarantine(relative);
                    return WaitAndFail();
                }
                catch (IOException ex)
                {
                    TryDelete(temporary);
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  [错误] 写入 " + relative + " 失败：" + ex.Message);
                    Console.ResetColor();
                    Log("IO-FAIL " + relative + " " + ex.Message);
                    return WaitAndFail();
                }
            }

            if (barRow >= 0) DrawProgress(barRow, broken.Count, broken.Count, written, watch);
            if (fileRow >= 0) DrawFile(fileRow, "全部完成");
            else Console.WriteLine("  → 全部完成");
            EnsureHidden(_cache);

            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("  ✔ 组件补全完成，正在启动 PCL_Plus……");
            Console.ResetColor();
            Thread.Sleep(220);
            FreeConsole();
            return true;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("  [错误] 自修复失败：" + ex.Message);
            Console.ResetColor();
            Log("REPAIR-FATAL " + ex);
            return WaitAndFail();
        }
    }

    private static void DrawHeader(PayloadManifest manifest)
    {
        string version = string.IsNullOrWhiteSpace(manifest.ProductVersion)
            ? manifest.Version
            : manifest.ProductVersion;

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine();
        Console.WriteLine("  ────────────────────────────────────────────────────────────");
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine("   PCL_Plus NG v1.0 Beta3(2f)   ·   Self-Healing Launcher");
        Console.ForegroundColor = ConsoleColor.DarkCyan;
        Console.WriteLine("   .pcl_cache   /   SHA256   /   Serial Repair");
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("  ────────────────────────────────────────────────────────────");
        Console.ResetColor();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine("  版本 " + version + "    根目录 " + _root);
        Console.ResetColor();
        Console.WriteLine();
    }

    private static void DrawProgress(int row, int done, int total, long bytes, Stopwatch watch)
    {
        int width = Math.Clamp(SafeWindowWidth() - 22, 24, 44);
        double ratio = total == 0 ? 0 : (double)done / total;
        int filled = (int)Math.Round(ratio * width);
        string bar = new string('█', filled) + new string('░', width - filled);
        double speed = bytes / 1024d / 1024d / Math.Max(0.001, watch.Elapsed.TotalSeconds);
        string line = $"  [{bar}] {ratio * 100,3:F0}%  {done}/{total}  {speed,5:F1} MB/s";

        try
        {
            Console.SetCursorPosition(0, row);
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write(line.PadRight(Math.Max(0, SafeWindowWidth() - 1)));
            Console.ResetColor();
        }
        catch
        {
            // 控制台被重定向时忽略绘制失败。
        }
    }

    private static void DrawFile(int row, string file)
    {
        try
        {
            Console.SetCursorPosition(0, row);
            Console.ForegroundColor = ConsoleColor.DarkGray;
            string line = "  → " + file;
            int width = Math.Max(0, SafeWindowWidth() - 1);
            Console.Write(line.Length > width ? line[..width] : line.PadRight(width));
            Console.ResetColor();
        }
        catch
        {
            // 忽略绘制失败。
        }
    }

    private static bool WaitAndFail()
    {
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine("  按任意键退出……");
        Console.ResetColor();
        try
        {
            Console.ReadKey(true);
        }
        catch (InvalidOperationException)
        {
            Thread.Sleep(3000);
        }

        FreeConsole();
        return false;
    }

    private static void PrintQuarantine(string relative)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("  [警告] 文件 " + relative + " 访问被拒绝，疑似被安全软件隔离。");
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("  [提示] 请将本整个文件夹添加至安全软件信任列表后再次启动。");
        Console.ResetColor();
        Log("QUARANTINE " + relative);
    }

    private static void Launch(string entry, string[] args)
    {
        var startInfo = new ProcessStartInfo(entry)
        {
            WorkingDirectory = _cache,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // 让主程序把数据目录放在根目录，而不是隐藏的缓存目录里。
        startInfo.Environment["PCL_BASE_DIR"] = _root;
        foreach (string argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            if (Process.Start(startInfo) == null)
            {
                Fatal("主程序启动失败，请检查安全软件是否拦截了 PCL_Plus。");
                return;
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
        {
            Fatal("主程序要求管理员权限。请右键启动桩，选择“以管理员身份运行”。");
            return;
        }

        Log("LAUNCH " + entry + " " + string.Join(' ', args));
    }

    private static void WriteVerifiedState(string manifestHash)
    {
        try
        {
            var state = new VerifyState
            {
                ManifestHash = manifestHash,
                VerifiedAt = DateTimeOffset.Now
            };
            File.WriteAllText(
                Path.Combine(_cache, StateFileName),
                JsonSerializer.Serialize(state),
                new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Log("STATE-WRITE-FAIL " + ex.Message);
        }
    }

    private static void EnsureHidden(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Hidden) == 0)
            {
                File.SetAttributes(path, attributes | FileAttributes.Hidden);
            }
        }
        catch (Exception ex)
        {
            Log("HIDE-FAIL " + path + " " + ex.Message);
        }
    }

    private static string Sha256File(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize,
            FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string Normalize(string relative) =>
        relative.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // 忽略清理失败。
        }
    }

    private static void ClearConsole()
    {
        try
        {
            Console.BackgroundColor = ConsoleColor.Black;
            Console.Clear();
        }
        catch
        {
            // 忽略。
        }
    }

    private static void TrySetConsoleSize()
    {
        try
        {
            int width = Math.Min(110, Console.LargestWindowWidth);
            int height = Math.Min(30, Console.LargestWindowHeight);
            Console.SetWindowSize(width, height);
            Console.SetBufferSize(width, Math.Max(height, 300));
        }
        catch
        {
            // 某些终端不允许调整大小，保持默认即可。
        }
    }

    private static int SafeWindowWidth()
    {
        try
        {
            return Math.Max(40, Console.WindowWidth);
        }
        catch
        {
            return 80;
        }
    }

    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(_logPath,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine,
                Encoding.UTF8);
        }
        catch
        {
            // 日志失败不影响启动。
        }
    }

    private static void Fatal(string message)
    {
        Log("FATAL " + message);
        try
        {
            if (GetConsoleWindow() != IntPtr.Zero)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("  [错误] " + message);
                Console.ResetColor();
            }
            else
            {
                MessageBoxW(IntPtr.Zero, message, "PCL_Plus 启动器", 0x00000010);
            }
        }
        catch
        {
            // 最后的兜底：无 UI 时直接退出。
        }
    }

    private static void AllocConsole()
    {
        if (!Kernel32.AllocConsole())
        {
            // 已有控制台或分配失败，继续使用现有输出。
        }
    }

    private static void FreeConsole() => Kernel32.FreeConsole();

    private static IntPtr GetConsoleWindow() => Kernel32.GetConsoleWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private sealed class PayloadManifest
    {
        public string Entry { get; set; } = "LivingPCL.exe";
        public string Version { get; set; } = string.Empty;
        public string ProductVersion { get; set; } = string.Empty;
        public List<PayloadFile> Files { get; set; } = new();
    }

    private sealed class PayloadFile
    {
        public string Path { get; set; } = string.Empty;
        public long Length { get; set; }
        public string Sha256 { get; set; } = string.Empty;
    }

    private sealed class VerifyState
    {
        public string ManifestHash { get; set; } = string.Empty;
        public DateTimeOffset VerifiedAt { get; set; }
    }

    private static class Kernel32
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool AllocConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeConsole();

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetConsoleWindow();
    }
}


