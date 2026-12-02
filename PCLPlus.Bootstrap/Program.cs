using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace PCLPlus.Bootstrap;

/// <summary>
/// PCL_Plus 自修复启动桩。
/// 根目录只保留本 exe，主程序与依赖放在同目录的 .pcl_cache 中。
/// 全部文件校验通过时直接启动；缺失或损坏时才在窗口里串行补全。
/// </summary>
internal static class Program
{
    private const string CacheFolderName = ".pcl_cache";
    private const string PayloadResource = "payload.zip";
    private const string ManifestResource = "payload.manifest.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static string _root = string.Empty;
    private static string _cache = string.Empty;
    private static string _logPath = string.Empty;
    private static BootstrapWindow _window = null!;
    private static volatile bool _closed;

    [STAThread]
    private static int Main(string[] args)
    {
        Application app = new()
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };

        _window = new BootstrapWindow();
        app.MainWindow = _window;
        _window.Closed += (_, _) => _closed = true;

        _window.Loaded += async (_, _) =>
        {
            try
            {
                bool launched = await Task.Run(() => Run(args));
                if (launched || _closed)
                {
                    _window.Close();
                    app.Shutdown();
                }
            }
            catch (BootstrapFailure failure)
            {
                ShowFailure(failure.Message);
            }
            catch (Exception ex)
            {
                Log("FATAL " + ex);
                ShowFailure("启动器初始化失败：" + ex.Message);
            }
        };

        _window.Show();
        return app.Run();
    }

    private static bool Run(string[] args)
    {
        _root = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _cache = Path.Combine(_root, CacheFolderName);
        _logPath = Path.Combine(Path.GetTempPath(), "PCL_Plus_Bootstrap.log");

        Ui(window =>
        {
            window.SetStatus("正在校验启动器组件…");
            window.SetDetail("目标目录：./" + CacheFolderName + "/");
            window.SetProgress(0);
        });

        Directory.CreateDirectory(_cache);
        EnsureHidden(_cache);

        PayloadManifest manifest = LoadManifest()
            ?? throw new BootstrapFailure("启动器组件清单缺失，请重新下载完整的 PCL_Plus 压缩包。");
        if (manifest.Files.Count == 0)
        {
            throw new BootstrapFailure("启动器组件清单为空，请重新下载完整的 PCL_Plus 压缩包。");
        }

        if (!ShouldSkipForNewerVersion(manifest))
        {
            List<PayloadFile> broken = manifest.Files.Where(file => !IsIntact(file)).ToList();
            if (broken.Count > 0)
            {
                Repair(manifest, broken);
            }
        }

        string entry = Path.Combine(_cache, Normalize(manifest.Entry));
        if (!File.Exists(entry))
        {
            throw new BootstrapFailure("主程序不存在，无法启动。请重新下载完整的 PCL_Plus 压缩包。");
        }

        Ui(window =>
        {
            window.SetStatus("组件完整，正在启动 PCL_Plus…");
            window.SetDetail("启动参数：" + (args.Length == 0 ? "无" : string.Join(' ', args)));
            window.SetProgress(100);
        });

        Launch(entry, args);
        return true;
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

    private static void Repair(PayloadManifest manifest, List<PayloadFile> broken)
    {
        Ui(window =>
        {
            window.SetStatus("[BOOTSTRAPPER] 检测到主程序组件缺失或损坏");
            window.SetDetail("[SELF-HEAL] 进入文件补全模式，目标目录：./" + CacheFolderName + "/");
            window.SetProgress(0);
        });

        using Stream? payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResource);
        if (payload == null)
        {
            throw new BootstrapFailure("启动器未内置组件载荷，请重新下载完整的 PCL_Plus 压缩包。");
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

            Ui(window =>
            {
                window.SetStatus("正在补全组件 " + index + " / " + broken.Count);
                window.SetDetail("[SELF-HEAL] 写入 " + relative);
                window.SetProgress((index - 1) * 100.0 / broken.Count);
            });

            try
            {
                ZipArchiveEntry entry = archive.GetEntry(relative)
                                        ?? archive.GetEntry(relative.Replace('/', '\\'))
                                        ?? throw new BootstrapFailure("载荷中缺少 " + relative);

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
                    Log("HASH-MISMATCH " + relative);
                    throw new BootstrapFailure(
                        "文件 " + relative + " 写入后哈希不匹配，已停止补全。\n请重新下载完整的 PCL_Plus 压缩包。");
                }

                File.Move(temporary, destination, overwrite: true);
                Log("REPAIRED " + relative);

                Ui(window =>
                {
                    window.SetDetail("[" + index + "/" + broken.Count + "] 写入" + relative + " …… OK 哈希校验通过");
                    window.SetProgress(index * 100.0 / broken.Count);
                });

                Thread.Sleep(60);
            }
            catch (UnauthorizedAccessException)
            {
                TryDelete(temporary);
                Log("QUARANTINE " + relative);
                throw new BootstrapFailure(QuarantineMessage(relative));
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 5 or 32)
            {
                TryDelete(temporary);
                Log("QUARANTINE " + relative);
                throw new BootstrapFailure(QuarantineMessage(relative));
            }
            catch (IOException ex)
            {
                TryDelete(temporary);
                Log("IO-FAIL " + relative + " " + ex.Message);
                throw new BootstrapFailure("写入 " + relative + " 失败：" + ex.Message);
            }
        }

        EnsureHidden(_cache);
        Ui(window =>
        {
            window.SetStatus("组件补全完成");
            window.SetDetail("所有文件均通过 SHA256 校验，正在启动 PCL_Plus…");
            window.SetProgress(100);
        });
        Thread.Sleep(250);
    }

    private static string QuarantineMessage(string relative) =>
        "[警告] 文件 " + relative + " 访问被拒绝，疑似被安全软件隔离。\n" +
        "[提示] 请将本整个文件夹添加至安全软件信任列表后再次启动。";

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
                throw new BootstrapFailure("主程序启动失败，请检查安全软件是否拦截了 PCL_Plus。");
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 740)
        {
            throw new BootstrapFailure("主程序要求管理员权限。请右键启动桩，选择“以管理员身份运行”。");
        }

        Log("LAUNCH " + entry + " " + string.Join(' ', args));    }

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

    private static void Ui(Action<BootstrapWindow> update)
    {
        if (_closed)
        {
            return;
        }

        try
        {
            _window.Dispatcher.Invoke(() => update(_window));
        }
        catch (Exception ex)
        {
            Log("UI-FAIL " + ex.Message);
        }
    }

    private static void ShowFailure(string message)
    {
        try
        {
            _window.Dispatcher.Invoke(() =>
            {
                _window.SetStatus("启动失败");
                _window.SetDetail("请根据下方提示处理后重新启动。");
                _window.SetProgress(0);
                _window.ShowError(message);
            });
        }
        catch (Exception ex)
        {
            Log("FAILURE-UI-FAIL " + ex.Message);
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

    private sealed class BootstrapFailure : Exception
    {
        public BootstrapFailure(string message) : base(message)
        {
        }
    }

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
}
