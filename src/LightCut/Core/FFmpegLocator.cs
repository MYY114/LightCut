using System.IO;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace LightCut.Core;

public sealed record DownloadProgress(long ReceivedBytes, long TotalBytes)
{
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)ReceivedBytes / TotalBytes, 0, 1) : 0;
    public double MegaBytesReceived => ReceivedBytes / 1024d / 1024d;
}

/// <summary>
/// 负责定位 FFmpeg。查找顺序：环境变量 → 用户手动指定 → 程序目录 tools → 用户数据目录 bin → PATH。
/// </summary>
public sealed class FFmpegLocator
{
    public const string DownloadUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";
    public const string MirrorBase = "https://registry.npmmirror.com/-/binary/ffmpeg-static/b6.1.1";

    private static FFmpegLocator? _instance;
    public static FFmpegLocator Instance => _instance ??= new FFmpegLocator();

    private string? _ffmpeg;
    private string? _ffprobe;
    private bool _resolved;

    public string? FFmpegPath { get { EnsureResolved(); return _ffmpeg; } }
    public string? FFprobePath { get { EnsureResolved(); return _ffprobe; } }
    public bool IsAvailable => File.Exists(FFmpegPath) && File.Exists(FFprobePath);

    public static string AppDir => AppContext.BaseDirectory;
    public static string ToolsDir => Path.Combine(AppDir, "tools");
    public static string UserDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LightCut");
    public static string BinDir => Path.Combine(UserDataDir, "bin");
    public static string SettingsPath => Path.Combine(UserDataDir, "settings.json");

    public void Refresh()
    {
        _resolved = false;
        _ffmpeg = null;
        _ffprobe = null;
    }

    private void EnsureResolved()
    {
        if (_resolved) return;
        _resolved = true;

        var candidates = new List<string>();

        var env = Environment.GetEnvironmentVariable("LIGHTCUT_FFMPEG");
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);

        var configured = ReadConfiguredPath();
        if (!string.IsNullOrWhiteSpace(configured)) candidates.Add(configured);

        candidates.Add(Path.Combine(ToolsDir, "ffmpeg.exe"));
        candidates.Add(Path.Combine(BinDir, "ffmpeg.exe"));

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(Path.Combine(dir.Trim(), "ffmpeg.exe"));
        }

        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate)) continue;
            var probe = Path.Combine(Path.GetDirectoryName(candidate) ?? "", "ffprobe.exe");
            _ffmpeg = candidate;
            _ffprobe = File.Exists(probe) ? probe : null;
            if (_ffprobe != null) return;
        }

        _ffmpeg = null;
        _ffprobe = null;
    }

    public static string? ReadConfiguredPath()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            if (doc.RootElement.TryGetProperty("ffmpegPath", out var el) && el.ValueKind == JsonValueKind.String)
                return el.GetString();
        }
        catch
        {
            // 配置损坏时忽略
        }
        return null;
    }

    public static void SaveConfiguredPath(string? path)
    {
        try
        {
            Directory.CreateDirectory(UserDataDir);
            var payload = new Dictionary<string, string?> { ["ffmpegPath"] = path };
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 忽略写入失败
        }
        Instance.Refresh();
    }

    /// <summary>下载并解压 FFmpeg 到用户数据目录。先试 GitHub，超时后自动切国内镜像。</summary>
    public async Task DownloadAsync(IProgress<DownloadProgress>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(UserDataDir);

        Exception? firstError = null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
            await DownloadFromGithubAsync(progress, linked.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            firstError = ex;
        }

        if (!IsAvailable)
        {
            try
            {
                await DownloadFromMirrorAsync(progress, token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("下载 FFmpeg 失败：" + (firstError?.Message ?? "") + " / " + ex.Message, ex);
            }
        }

        Refresh();
        if (!IsAvailable) throw new InvalidOperationException("FFmpeg 解压完成，但未找到可执行文件。");
    }

    private async Task DownloadFromGithubAsync(IProgress<DownloadProgress>? progress, CancellationToken token)
    {
        var zipPath = Path.Combine(UserDataDir, "ffmpeg-download.zip");

        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        using (var response = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;
            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var target = File.Create(zipPath);
            var buffer = new byte[81920];
            long received = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read <= 0) break;
                await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                received += read;
                progress?.Report(new DownloadProgress(received, total));
            }
        }

        await Task.Run(() => ExtractBinaries(zipPath), token).ConfigureAwait(false);
        try { File.Delete(zipPath); } catch { }
    }

    private async Task DownloadFromMirrorAsync(IProgress<DownloadProgress>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(BinDir);
        var files = new[] { ("ffmpeg.exe", "ffmpeg-win32-x64.gz"), ("ffprobe.exe", "ffprobe-win32-x64.gz") };
        var totalSteps = files.Length;

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        for (var i = 0; i < files.Length; i++)
        {
            var (exeName, remoteName) = files[i];
            var dest = Path.Combine(BinDir, exeName);
            var temp = dest + ".gz";

            using (var response = await http.GetAsync($"{MirrorBase}/{remoteName}", HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? -1;
                await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                await using var target = File.Create(temp);
                var buffer = new byte[81920];
                long received = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer, token).ConfigureAwait(false);
                    if (read <= 0) break;
                    await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    received += read;
                    progress?.Report(new DownloadProgress(received, total));
                }
            }

            await using (var input = File.OpenRead(temp))
            await using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            await using (var output = File.Create(dest))
            {
                await gzip.CopyToAsync(output, token).ConfigureAwait(false);
            }
            try { File.Delete(temp); } catch { }
            progress?.Report(new DownloadProgress(totalSteps * 1000, totalSteps * 1000));
        }
    }

    private static void ExtractBinaries(string zipPath)
    {
        Directory.CreateDirectory(BinDir);
        using var archive = ZipFile.OpenRead(zipPath);
        var wanted = new[] { "ffmpeg.exe", "ffprobe.exe" };
        foreach (var entry in archive.Entries)
        {
            var fileName = Path.GetFileName(entry.FullName);
            if (!wanted.Contains(fileName, StringComparer.OrdinalIgnoreCase)) continue;
            var dest = Path.Combine(BinDir, fileName);
            entry.ExtractToFile(dest, true);
        }
    }

    /// <summary>运行 ffmpeg -version 做一次探活。</summary>
    public bool Verify(out string message)
    {
        message = "";
        if (!IsAvailable)
        {
            message = "未找到 ffmpeg.exe / ffprobe.exe";
            return false;
        }
        try
        {
            var psi = new ProcessStartInfo(FFmpegPath!, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            message = text.Split('\n').FirstOrDefault()?.Trim() ?? "";
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }
}

