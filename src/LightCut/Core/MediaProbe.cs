using System.IO;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace LightCut.Core;

public sealed class MediaInfo
{
    public string Path { get; set; } = "";
    public double Duration { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double Fps { get; set; } = 30;
    public bool HasVideo { get; set; }
    public bool HasAudio { get; set; }
    public string VideoCodec { get; set; } = "";
    public string AudioCodec { get; set; } = "";
    public int SampleRate { get; set; } = 48000;
    public int Channels { get; set; } = 2;
    public long BitrateKbps { get; set; }
    public string FormatName { get; set; } = "";

    public bool IsAudioOnly => HasAudio && !HasVideo;

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (HasVideo) parts.Add($"{Width}×{Height} {Fps:0.##}fps");
            if (HasAudio) parts.Add($"{AudioCodec} {SampleRate / 1000.0:0.#}kHz {Channels}ch");
            parts.Add($"{Duration:0.##}s");
            return string.Join(" · ", parts);
        }
    }
}

public static class MediaProbe
{
    private sealed record CacheEntry(long Size, DateTime Modified, MediaInfo Info);

    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<MediaInfo?> ProbeAsync(string path) => Task.Run(() => Probe(path));

    public static MediaInfo? Probe(string path, bool useCache = true, CancellationToken token = default)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(path);
            if (!File.Exists(full)) return null;

            if (useCache)
            {
                var fi = new FileInfo(full);
                if (Cache.TryGetValue(full, out var entry) && entry.Size == fi.Length && entry.Modified == fi.LastWriteTimeUtc)
                    return entry.Info;
            }

            var locator = FFmpegLocator.Instance;
            if (!locator.IsAvailable || locator.FFprobePath == null) return null;

            var psi = new ProcessStartInfo(locator.FFprobePath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-print_format");
            psi.ArgumentList.Add("json");
            psi.ArgumentList.Add("-show_format");
            psi.ArgumentList.Add("-show_streams");
            psi.ArgumentList.Add(full);

            using var process = Process.Start(psi);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            if (!WaitForProcess(process, 20000, token)) return null;
            var stdout = output.GetAwaiter().GetResult();
            errors.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) return null;

            var info = Parse(full, stdout);
            if (info == null) return null;

            var fileInfo = new FileInfo(full);
            Cache[full] = new CacheEntry(fileInfo.Length, fileInfo.LastWriteTimeUtc, info);
            return info;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
    }

    // 调用前必须同时排空 stdout 和 stderr，避免任一管道塞满后阻塞。
    internal static bool WaitForProcess(Process process, int timeoutMs, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(timeoutMs);
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); process.WaitForExit(2000); } catch (InvalidOperationException) { }
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static MediaInfo? Parse(string path, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var info = new MediaInfo { Path = path };

        if (root.TryGetProperty("format", out var format))
        {
            info.Duration = ReadDouble(format, "duration");
            info.BitrateKbps = (long)(ReadDouble(format, "bit_rate") / 1000d);
            if (format.TryGetProperty("format_name", out var fn))
                info.FormatName = fn.GetString() ?? "";
        }

        if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var stream in streams.EnumerateArray())
            {
                var type = stream.TryGetProperty("codec_type", out var ct) ? ct.GetString() ?? "" : "";
                if (type == "video" && !info.HasVideo)
                {
                    // 跳过封面图
                    var disposition = stream.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
                    if (disposition) continue;
                    info.HasVideo = true;
                    info.Width = stream.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                    info.Height = stream.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                    info.VideoCodec = stream.TryGetProperty("codec_name", out var cn) ? cn.GetString() ?? "" : "";
                    var fps = ParseFraction(stream, "avg_frame_rate");
                    if (fps <= 0) fps = ParseFraction(stream, "r_frame_rate");
                    if (fps > 0) info.Fps = fps;
                }
                else if (type == "audio" && !info.HasAudio)
                {
                    info.HasAudio = true;
                    info.AudioCodec = stream.TryGetProperty("codec_name", out var cn) ? cn.GetString() ?? "" : "";
                    info.SampleRate = stream.TryGetProperty("sample_rate", out var sr) && int.TryParse(sr.GetString(), out var srVal) ? srVal : 48000;
                    info.Channels = stream.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 2;
                }
            }
        }

        if (!double.IsFinite(info.Duration) || info.Duration > int.MaxValue) return null;
        if (info.Duration <= 0 && info.HasVideo)
        {
            // 无时长信息时退化为 0.1，避免除零
            info.Duration = 0.1;
        }
        return info;
    }

    private static double ParseFraction(JsonElement stream, string name)
    {
        if (!stream.TryGetProperty(name, out var el)) return 0;
        var text = el.GetString();
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var parts = text.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var num) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var den) && den > 0)
            return num / den;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var single) ? single : 0;
    }

    private static double ReadDouble(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var el)) return 0;
        return el.ValueKind switch
        {
            JsonValueKind.String => double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0,
            JsonValueKind.Number => el.GetDouble(),
            _ => 0
        };
    }

    public static void ClearCache() => Cache.Clear();
}

