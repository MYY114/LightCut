using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace LightCut.Core;

public sealed class RenderOptions
{
    public string OutputPath { get; set; } = "";
    public bool Preview { get; set; }
    public int PreviewHeight { get; set; } = 480;
    public string Preset { get; set; } = "veryfast";
    public int Crf { get; set; } = 20;
    public bool IncludeAudio { get; set; } = true;
    public bool Overwrite { get; set; } = true;
}

public sealed class RenderProgressInfo
{
    public double Fraction { get; set; }
    public double OutputSeconds { get; set; }
    public double Speed { get; set; }
    public string Stage { get; set; } = "";
}

public sealed class RenderResult
{
    public bool Success { get; set; }
    public bool Cancelled { get; set; }
    public string Message { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public string Log { get; set; } = "";
    public double Duration { get; set; }
    public TimeSpan Elapsed { get; set; }

    public static RenderResult Fail(string message, string log = "") => new() { Success = false, Message = message, Log = log };
}

public static class RenderEngine
{
    public static (int Width, int Height) ComputeOutputSize(Project project, bool preview, int previewHeight = 480)
    {
        var w = Math.Max(2, project.Width);
        var h = Math.Max(2, project.Height);
        if (preview)
        {
            h = Math.Clamp(previewHeight, 2, h);
            w = (int)Math.Round(project.Width * (h / (double)project.Height));
        }
        return (MakeEven(Math.Max(2, w)), MakeEven(h));
    }

    private static int MakeEven(int v) => v % 2 == 0 ? v : v + 1;

    public static async Task<RenderResult> RenderAsync(Project project, RenderOptions options,
        IProgress<RenderProgressInfo>? progress = null, CancellationToken token = default)
    {
        // 在调用线程拍快照。后续探测和进程启动都不占用 UI 线程。
        var snapshot = project.Clone();
        try
        {
            return await Task.Run(() => RenderCoreAsync(snapshot, options, progress, token), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new RenderResult { Cancelled = true, Message = "渲染已取消。" };
        }
        catch (Exception ex)
        {
            return RenderResult.Fail("无法准备渲染：" + ex.Message);
        }
    }

    private static async Task<RenderResult> RenderCoreAsync(Project project, RenderOptions options,
        IProgress<RenderProgressInfo>? progress, CancellationToken token)
    {
        var outputPath = Path.GetFullPath(options.OutputPath);
        if (project.UsesSource(outputPath)) return RenderResult.Fail("不能覆盖源素材，请另选输出文件。");
        if (!string.Equals(Path.GetExtension(outputPath), ".mp4", StringComparison.OrdinalIgnoreCase))
            return RenderResult.Fail("输出文件需要使用 .mp4 扩展名。");
        var validation = FilterGraphBuilder.Validate(project, out _);
        if (validation != null) return RenderResult.Fail(validation);

        var locator = FFmpegLocator.Instance;
        if (!locator.IsAvailable) return RenderResult.Fail("没有找到 FFmpeg，请先在设置里下载或指定 ffmpeg.exe。");

        var (width, height) = ComputeOutputSize(project, options.Preview, options.PreviewHeight);
        var fps = Math.Min(Math.Max(project.Fps, 1), 120);

        var graph = FilterGraphBuilder.Build(project, width, height, fps, options.IncludeAudio, token);
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tempGraph = Path.Combine(Path.GetTempPath(), "lightcut_graph_" + Guid.NewGuid().ToString("N") + ".txt");
        var partPath = Path.Combine(dir!, $".lightcut-{Guid.NewGuid():N}.part.mp4");
        var args = new List<string>
        {
            "-y", "-hide_banner", "-nostdin", "-loglevel", "error",
            "-progress", "pipe:1"
        };
        args.AddRange(graph.InputArguments);
        args.Add("-filter_complex_script");
        args.Add(tempGraph);
        args.Add("-map");
        args.Add($"[{graph.VideoOut}]");
        if (graph.HasAudio && graph.AudioOut != null)
        {
            args.Add("-map");
            args.Add($"[{graph.AudioOut}]");
        }

        args.AddRange(new[]
        {
            "-c:v", "libx264",
            "-preset", options.Preset,
            "-crf", options.Crf.ToString(CultureInfo.InvariantCulture),
            "-pix_fmt", "yuv420p",
            "-r", fps.ToString("0.###", CultureInfo.InvariantCulture)
        });

        if (graph.HasAudio && graph.AudioOut != null)
            args.AddRange(new[] { "-c:a", "aac", "-b:a", options.Preview ? "128k" : "192k", "-ar", "48000", "-ac", "2" });
        else
            args.Add("-an");

        args.AddRange(new[] { "-movflags", "+faststart", "-t", graph.Duration.ToString("0.###", CultureInfo.InvariantCulture), partPath });

        var log = new StringBuilder();
        var started = DateTime.UtcNow;
        var lastReport = DateTime.UtcNow;

        try
        {
            token.ThrowIfCancellationRequested();
            File.WriteAllText(tempGraph, graph.Text, new UTF8Encoding(false));
            var psi = new ProcessStartInfo(locator.FFmpegPath!)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var process = new Process { StartInfo = psi };
            process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lock (log)
                {
                    log.AppendLine(e.Data);
                    if (log.Length > 40000) log.Remove(0, log.Length - 30000);
                }
            };

            if (!process.Start()) return RenderResult.Fail("无法启动 FFmpeg 进程。");
            process.BeginErrorReadLine();

            using var registration = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            });

            // 取消时由注册回调终止进程，等它释放文件后再清理临时输出。
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (!token.IsCancellationRequested) ParseProgressLine(line, graph.Duration, progress, ref lastReport);
            }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            if (process.ExitCode != 0)
            {
                var tail = TakeTail(log.ToString(), 6);
                return RenderResult.Fail("FFmpeg 渲染失败（退出码 " + process.ExitCode + "）。\n" + tail, log.ToString());
            }

            if (!File.Exists(partPath)) return RenderResult.Fail("FFmpeg 没有产出文件。\n" + TakeTail(log.ToString(), 6), log.ToString());

            if (new FileInfo(partPath).Length == 0) return RenderResult.Fail("输出文件为空，未替换原文件。");
            token.ThrowIfCancellationRequested();
            File.Move(partPath, outputPath, options.Overwrite);

            progress?.Report(new RenderProgressInfo { Fraction = 1, OutputSeconds = graph.Duration, Stage = "完成" });
            return new RenderResult
            {
                Success = true,
                OutputPath = outputPath,
                Duration = graph.Duration,
                Log = log.ToString(),
                Elapsed = DateTime.UtcNow - started,
                Message = $"渲染完成，共 {graph.Duration:0.##} 秒。"
            };
        }
        catch (OperationCanceledException)
        {
            return new RenderResult { Cancelled = true, Message = "渲染已取消。", Log = log.ToString() };
        }
        catch (Exception ex)
        {
            return RenderResult.Fail("渲染出错：" + ex.Message, log.ToString());
        }
        finally
        {
            TryDelete(partPath);
            TryDelete(tempGraph);
        }
    }

    private static void ParseProgressLine(string line, double duration, IProgress<RenderProgressInfo>? progress, ref DateTime lastReport)
    {
        if (progress == null) return;
        if (line.StartsWith("out_time_us=", StringComparison.OrdinalIgnoreCase))
        {
            if (long.TryParse(line.Substring(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us))
            {
                var seconds = us / 1_000_000d;
                var fraction = duration > 0 ? Math.Clamp(seconds / duration, 0, 0.999) : 0;
                var now = DateTime.UtcNow;
                if ((now - lastReport).TotalMilliseconds < 200) return;
                lastReport = now;
                progress.Report(new RenderProgressInfo { Fraction = fraction, OutputSeconds = seconds, Stage = "合成中" });
            }
        }
        else if (line.StartsWith("speed=", StringComparison.OrdinalIgnoreCase))
        {
            var text = line.Substring(6).TrimEnd('x', ' ');
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
                progress.Report(new RenderProgressInfo { Fraction = -1, Speed = speed, Stage = "合成中" });
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string TakeTail(string text, int lines)
    {
        var all = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)));
    }
}

