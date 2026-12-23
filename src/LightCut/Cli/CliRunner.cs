using System.Windows.Forms;
using System.Drawing;
using LightCut.UI;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LightCut.Core;

namespace LightCut.Cli;

public static class CliRunner
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    private const int AttachParentProcess = -1;

    public static bool ShouldHandle(string[] args)
    {
        if (args.Length == 0) return false;
        var first = args[0];
        return first is "--export" or "--probe" or "--selftest" or "--ffmpeg" or "--dumpgraph" or "--playtest" or "--version" or "-h" or "--help";
    }

    public static int Run(string[] args)
    {
        AttachConsole(AttachParentProcess);
        Console.OutputEncoding = Encoding.UTF8;

        try
        {
            var command = args[0];
            var options = ParseOptions(args);

            var logPath = options.GetValueOrDefault("log");
            if (!string.IsNullOrWhiteSpace(logPath))
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(logPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var fileWriter = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };
                Console.SetOut(new TeeWriter(Console.Out, fileWriter));
            }

            switch (command)
            {
                case "--version":
                    Console.WriteLine("LightCut " + typeof(CliRunner).Assembly.GetName().Version);
                    Console.WriteLine("FFmpeg: " + (FFmpegLocator.Instance.FFmpegPath ?? "(未找到)"));
                    return 0;

                case "-h":
                case "--help":
                    PrintUsage();
                    return 0;

                case "--ffmpeg":
                    var locator = FFmpegLocator.Instance;
                    Console.WriteLine("ffmpeg : " + (locator.FFmpegPath ?? "(未找到)"));
                    Console.WriteLine("ffprobe: " + (locator.FFprobePath ?? "(未找到)"));
                    return locator.IsAvailable ? 0 : 1;

                case "--probe":
                    return ProbeCommand(options);

                case "--export":
                    return ExportCommand(options).GetAwaiter().GetResult();

                case "--dumpgraph":
                    return DumpGraphCommand(options);

                case "--playtest":
                    return PlayTestCommand(options);

                case "--selftest":
                    return SelfTest.Run(options.GetValueOrDefault("dir") ?? Path.Combine(Path.GetTempPath(), "lightcut-selftest")).GetAwaiter().GetResult();
            }

            PrintUsage();
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("错误：" + ex.Message);
            return 1;
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--")) continue;
            var key = arg.TrimStart('-');
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
            {
                map[key] = args[i + 1];
                i++;
            }
            else
            {
                map[key] = "true";
            }
        }
        return map;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("LightCut 轻剪 - 命令行模式");
        Console.WriteLine();
        Console.WriteLine("  LightCut.exe --export <项目.lcproj> --out <输出.mp4> [--preview] [--height 480]");
        Console.WriteLine("  LightCut.exe --probe <媒体文件>");
        Console.WriteLine("  LightCut.exe --dumpgraph <项目.lcproj> [--out graph.txt]");
        Console.WriteLine("  LightCut.exe --selftest [--dir <工作目录>]");
        Console.WriteLine("  LightCut.exe --playtest <视频文件>");
        Console.WriteLine("  LightCut.exe --ffmpeg");
    }

    private static int ProbeCommand(Dictionary<string, string> options)
    {
        var path = options.GetValueOrDefault("probe");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Console.WriteLine("找不到文件：" + path);
            return 1;
        }

        var info = MediaProbe.Probe(path);
        if (info == null)
        {
            Console.WriteLine("探测失败，请检查 FFmpeg 是否可用。");
            return 1;
        }

        var payload = new
        {
            path = info.Path,
            duration = Math.Round(info.Duration, 3),
            width = info.Width,
            height = info.Height,
            fps = Math.Round(info.Fps, 3),
            hasVideo = info.HasVideo,
            hasAudio = info.HasAudio,
            videoCodec = info.VideoCodec,
            audioCodec = info.AudioCodec,
            sampleRate = info.SampleRate,
            channels = info.Channels
        };
        Console.WriteLine(JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static async Task<int> ExportCommand(Dictionary<string, string> options)
    {
        var projectPath = options.GetValueOrDefault("export");
        var outputPath = options.GetValueOrDefault("out");
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
        {
            Console.WriteLine("找不到项目文件：" + projectPath);
            return 1;
        }
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            Console.WriteLine("缺少 --out 参数。");
            return 1;
        }

        if (string.Equals(Path.GetFullPath(projectPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("不能覆盖工程文件。");
            return 1;
        }
        var project = ProjectIO.Load(projectPath);
        var preview = options.ContainsKey("preview");
        var height = int.TryParse(options.GetValueOrDefault("height"), out var h) ? h : 480;

        var progress = new Progress<RenderProgressInfo>(p =>
        {
            if (p.Fraction >= 0) Console.Write($"\r进度 {p.Fraction * 100:0.0}%  ");
        });

        var result = await RenderEngine.RenderAsync(project, new RenderOptions
        {
            OutputPath = outputPath,
            Preview = preview,
            PreviewHeight = height,
            Preset = preview ? "ultrafast" : "veryfast",
            Crf = preview ? 30 : 20
        }, progress);

        Console.WriteLine();
        Console.WriteLine(result.Success ? "成功：" + result.OutputPath : "失败：" + result.Message);
        return result.Success ? 0 : 1;
    }

    private static int PlayTestCommand(Dictionary<string, string> options)
    {
        var file = options.GetValueOrDefault("playtest");
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
        {
            Console.WriteLine("找不到视频文件：" + file);
            return 1;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var form = new Form
        {
            Size = new Size(520, 340),
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-3000, -3000),
            Opacity = 0.02,
            Text = "playtest"
        };
        var panel = new PreviewPanel { Dock = DockStyle.Fill };
        form.Controls.Add(panel);
        form.Show();

        panel.LoadPreview(file);
        for (var i = 0; i < 12; i++)
        {
            Application.DoEvents();
            Thread.Sleep(100);
        }

        panel.Play();
        var maxPosition = 0d;
        for (var i = 0; i < 35; i++)
        {
            Application.DoEvents();
            Thread.Sleep(100);
            if (panel.Position > maxPosition) maxPosition = panel.Position;
        }
        panel.Pause();

        Console.WriteLine($"media={panel.HasMedia} duration={panel.MediaDuration:0.###} maxPosition={maxPosition:0.###}");
        var ok = panel.HasMedia && panel.MediaDuration > 0 && maxPosition > 0.4;
        form.Close();
        Console.WriteLine(ok ? "播放测试: PASS" : "播放测试: FAIL");
        return ok ? 0 : 1;
    }

    private static int DumpGraphCommand(Dictionary<string, string> options)
    {
        var projectPath = options.GetValueOrDefault("dumpgraph");
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
        {
            Console.WriteLine("找不到项目文件：" + projectPath);
            return 1;
        }
        var project = ProjectIO.Load(projectPath);
        var (w, h) = RenderEngine.ComputeOutputSize(project, false);
        var graph = FilterGraphBuilder.Build(project, w, h, project.Fps);
        Console.WriteLine(graph.Text);
        var outPath = options.GetValueOrDefault("out");
        if (!string.IsNullOrWhiteSpace(outPath)) File.WriteAllText(outPath, graph.Text, Encoding.UTF8);
        return 0;
    }
    private sealed class TeeWriter : TextWriter
    {
        private readonly TextWriter _primary;
        private readonly TextWriter _secondary;
        public TeeWriter(TextWriter primary, TextWriter secondary) { _primary = primary; _secondary = secondary; }
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) { _primary.Write(value); _secondary.Write(value); }
        public override void Write(string? value) { _primary.Write(value); _secondary.Write(value); }
        public override void WriteLine(string? value) { _primary.WriteLine(value); _secondary.WriteLine(value); }
        public override void Flush() { _primary.Flush(); _secondary.Flush(); }
    }
}

/// <summary>内置自检：生成测试素材 → 建项目 → 渲染 → 校验输出。</summary>
public static class SelfTest
{
    public static async Task<int> Run(string dir)
    {
        var locator = FFmpegLocator.Instance;
        if (!locator.IsAvailable)
        {
            Console.WriteLine("FFmpeg 不可用，自检终止。");
            return 1;
        }

        Directory.CreateDirectory(dir);
        Console.WriteLine("工作目录: " + dir);

        var clipA = Path.Combine(dir, "clip-a.mp4");
        var clipB = Path.Combine(dir, "clip-b.mp4");
        var music = Path.Combine(dir, "music.m4a");

        if (!File.Exists(clipA))
            Run(locator.FFmpegPath!, new[] { "-y", "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=6", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=6", "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", clipA });
        if (!File.Exists(clipB))
            Run(locator.FFmpegPath!, new[] { "-y", "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=s=854x480:r=25:d=4", "-f", "lavfi", "-i", "sine=frequency=880:sample_rate=44100:duration=4", "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", clipB });
        if (!File.Exists(music))
            Run(locator.FFmpegPath!, new[] { "-y", "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "sine=frequency=220:sample_rate=48000:duration=10", "-c:a", "aac", music });

        var project = new Project { Name = "自检项目", Width = 1280, Height = 720, Fps = 30 };
        var v1 = project.AddTrack(TrackKind.Video);
        var v2 = project.AddTrack(TrackKind.Video);
        var a1 = project.AddTrack(TrackKind.Audio);

        v1.Clips.Add(new Clip
        {
            SourcePath = clipA, DisplayName = "A-裁剪变速", SourceDuration = 6,
            InPoint = 1, OutPoint = 4, Speed = 1.5, TimelineStart = 0
        });
        v1.Clips.Add(new Clip
        {
            SourcePath = clipB, DisplayName = "B-慢放", SourceDuration = 4,
            InPoint = 0, OutPoint = 3, Speed = 0.5, TimelineStart = 3.0
        });
        v2.Clips.Add(new Clip
        {
            SourcePath = clipA, DisplayName = "A-上层", SourceDuration = 6,
            InPoint = 0, OutPoint = 1, Speed = 1, TimelineStart = 5.5
        });
        a1.Clips.Add(new Clip
        {
            SourcePath = music, DisplayName = "音乐", SourceDuration = 10,
            InPoint = 0, OutPoint = 8, Speed = 1, TimelineStart = 0.5,
            Volume = 0.5, FadeIn = 0.8, FadeOut = 0.8
        });

        Console.WriteLine("项目总时长: " + project.Duration.ToString("0.###", CultureInfo.InvariantCulture));

        var output = Path.Combine(dir, "out.mp4");
        var progress = new Progress<RenderProgressInfo>();
        var result = await RenderEngine.RenderAsync(project, new RenderOptions
        {
            OutputPath = output,
            Preset = "veryfast",
            Crf = 20
        }, progress);

        if (!result.Success)
        {
            Console.WriteLine("渲染失败: " + result.Message);
            Console.WriteLine(result.Log);
            return 1;
        }

        Console.WriteLine("渲染成功: " + result.OutputPath);

        // 校验输出
        var info = MediaProbe.Probe(output, useCache: false);
        if (info == null)
        {
            Console.WriteLine("校验失败：无法读取输出文件。");
            return 1;
        }

        var expected = project.Duration;
        var durationOk = Math.Abs(info.Duration - expected) < 0.45;
        var videoOk = info.HasVideo && info.Width == project.Width && info.Height == project.Height;
        var audioOk = info.HasAudio;

        Console.WriteLine($"输出: {info.Summary}");
        Console.WriteLine($"  时长 {info.Duration:0.###}s / 期望 {expected:0.###}s -> {(durationOk ? "PASS" : "FAIL")}");
        Console.WriteLine($"  画幅 {info.Width}x{info.Height} -> {(videoOk ? "PASS" : "FAIL")}");
        Console.WriteLine($"  音轨 {(audioOk ? "PASS" : "FAIL")}");

        // 预览渲染校验
        var previewOut = Path.Combine(dir, "preview.mp4");
        var previewResult = await RenderEngine.RenderAsync(project, new RenderOptions
        {
            OutputPath = previewOut,
            Preview = true,
            PreviewHeight = 360,
            Preset = "ultrafast",
            Crf = 30
        });
        if (previewResult.Success)
        {
            var pInfo = MediaProbe.Probe(previewOut, useCache: false);
            Console.WriteLine($"预览: {pInfo?.Summary}");
            var heightOk = pInfo != null && pInfo.Height == 360;
            Console.WriteLine($"  预览高度 360 -> {(heightOk ? "PASS" : "FAIL")}");
            if (!heightOk) videoOk = false;
        }
        else
        {
            Console.WriteLine("预览渲染失败: " + previewResult.Message);
            videoOk = false;
        }

        var pass = durationOk && videoOk && audioOk;
        Console.WriteLine(pass ? "自检结果: PASS" : "自检结果: FAIL");
        return pass ? 0 : 1;
    }

    private static void Run(string exe, string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p == null) throw new InvalidOperationException("无法启动 ffmpeg");
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException(err);
    }
}

