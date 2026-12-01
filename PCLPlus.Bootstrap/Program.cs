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
/// 全部文件校验通过时静默启动；缺失或损坏时才弹出控制台串行补全。
/// </summary>
internal static class Program
{
    private const string CacheFolderName = ".pcl_cache";
    private const string PayloadResource = "payload.zip";
    private const string ManifestResource = "payload.manifest.json";
    private const int FileAttributeHidden = 0x2;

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
        _root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _cache = Path.Combine(_root, CacheFolderName);
        _logPath = Path.Combine(Path.GetTempPath(), "PCL_Plus_Bootstrap.log");

        Directory.CreateDirectory(_cache);
        EnsureHidden(_cache);

        PayloadManifest? manifest = LoadManifest();
        if (manifest == null || manifest.Files.Count == 0)
        {
            Fatal("启动器组件清单缺失，请重新下载完整的 PCL_Plus 压缩包。");
            return 2;
        }

        // 在线更新会把 .pcl_cache 里的主程序换成更高版本；此时不能再用旧载荷把它覆盖回去。
        if (!ShouldSkipForNewerVersion(manifest))
        {
            List<PayloadFile> broken = manifest.Files.Where(file => !IsIntact(file)).ToList();
            if (broken.Count > 0)
            {
                if (!Repair(manifest, broken))
                {
                    return 3;
                }
            }
        }

        string entry = Path.Combine(_cache, Normalize(manifest.Entry));
        if (!File.Exists(entry))
        {
            Fatal("主程序不存在，无法启动。请重新下载完整的 PCL_Plus 压缩包。");
            return 4;
        }

        Launch(entry, args);
        return 0;
    }

    private static PayloadManifest? LoadManifest()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ManifestResource);
        if (stream == null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return JsonSerializer.Deserialize<PayloadManifest>(reader.ReadToEnd(), JsonOptions);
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

    private static bool IsIntact(PayloadFile file)    {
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
        Console.Title = "PCL_Plus 自修复";
        Console.OutputEncoding = Encoding.UTF8;

        Console.WriteLine("[BOOTSTRAPPER] 检测到主程序组件缺失或损坏");
        Console.WriteLine("[SELF-HEAL] 进入文件补全模式，目标目录：./" + CacheFolderName + "/");
        Console.WriteLine();

        try
        {
            using Stream? payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource);
            if (payload == null)
            {
                Console.WriteLine("[错误] 启动器未内置组件载荷，请重新下载完整的 PCL_Plus 压缩包。");
                return WaitAndFail();
            }

            using var archive = new ZipArchive(payload, ZipArchiveMode.Read);
            int index = 0;

            foreach (PayloadFile file in broken)
            {
                index++;
                string relative = Normalize(file.Path);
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
                        source.CopyTo(target, 81920);
                        target.Flush(true);
                    }

                    string actual = Sha256File(temporary);
                    if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(temporary);
                        Console.WriteLine("[错误] " + relative + " 写入后哈希不匹配，已停止补全。");
                        Log("HASH-MISMATCH " + relative);
                        return WaitAndFail();
                    }

                    File.Move(temporary, destination, overwrite: true);
                    Console.WriteLine("[" + index + "/" + broken.Count + "] 写入" + relative + " …… OK 哈希校验通过");
                    Log("REPAIRED " + relative);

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
                    Console.WriteLine("[错误] 写入 " + relative + " 失败：" + ex.Message);
                    Log("IO-FAIL " + relative + " " + ex.Message);
                    return WaitAndFail();
                }
            }

            EnsureHidden(_cache);
            Console.WriteLine();
            Console.WriteLine("组件补全完成，正在启动 PCL_Plus……");
            Thread.Sleep(300);
            FreeConsole();
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[错误] 自修复失败：" + ex.Message);
            Log("REPAIR-FATAL " + ex);
            return WaitAndFail();
        }
    }

    private static bool WaitAndFail()
    {
        Console.WriteLine();
        Console.WriteLine("按任意键退出……");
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
        Console.WriteLine("[警告] 文件 " + relative + " 访问被拒绝，疑似被安全软件隔离。");
        Console.WriteLine("[提示] 请将本整个文件夹添加至安全软件信任列表后再次启动。");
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

        if (Process.Start(startInfo) == null)
        {
            Fatal("主程序启动失败，请检查安全软件是否拦截了 PCL_Plus。");
            return;
        }

        Log("LAUNCH " + entry + " " + string.Join(' ', args));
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
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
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
                Console.WriteLine("[错误] " + message);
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
