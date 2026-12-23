using System.IO;
using System.Globalization;
using System.Text;

namespace LightCut.Core;

/// <summary>一条完整的 ffmpeg 渲染任务描述。</summary>
public sealed class FilterGraph
{
    public string Text { get; set; } = "";
    public List<string> InputArguments { get; set; } = new();
    public double Duration { get; set; }
    public bool HasAudio { get; set; }
    public string VideoOut { get; set; } = "vout";
    public string? AudioOut { get; set; }
    public int OutputWidth { get; set; }
    public int OutputHeight { get; set; }
}

/// <summary>
/// 把项目时间线编译成一个 filter_complex 脚本。
/// 结构：纯色底层 → 依次叠加每个视频片段 → 所有音频片段 adelay 后 amix。
/// </summary>
public static class FilterGraphBuilder
{
    private const int TimeBase = 90000;

    private static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Color(string hex)
    {
        var cleaned = (hex ?? "").Trim().TrimStart('#');
        return cleaned.Length == 6 && cleaned.All(Uri.IsHexDigit) ? "0x" + cleaned : "0x000000";
    }

    public static string? Validate(Project project, out List<string> missingFiles)
    {
        missingFiles = new List<string>();
        if (project.Duration <= 0.01) return "时间线是空的，先往轨道里放点素材。";

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in project.Tracks)
        {
            if (!track.Enabled) continue;
            foreach (var clip in track.Clips)
            {
                if (!clip.Enabled) continue;
                if (string.IsNullOrWhiteSpace(clip.SourcePath)) return "有片段缺少源文件路径。";
                if (!File.Exists(clip.SourcePath) && seen.Add(clip.SourcePath))
                    missingFiles.Add(clip.SourcePath);
            }
        }
        if (missingFiles.Count > 0)
            return "找不到素材文件：" + string.Join("、", missingFiles.Select(Path.GetFileName));
        return null;
    }

    public static FilterGraph Build(Project project, int outputWidth, int outputHeight, double outputFps,
        bool includeAudio = true, CancellationToken token = default)
    {
        var graph = new FilterGraph
        {
            Duration = project.Duration,
            OutputWidth = outputWidth,
            OutputHeight = outputHeight
        };

        var chains = new List<string>();
        var inputs = graph.InputArguments;

        // 输入 0：纯色底图，保证整条时间线长度一致
        inputs.Add("-f");
        inputs.Add("lavfi");
        inputs.Add("-i");
        inputs.Add($"color=c={Color(project.BackgroundColor)}:s={outputWidth}x{outputHeight}:r={Num(outputFps)}:d={Num(graph.Duration + 0.1)}");

        var index = 1;
        var entries = new List<Entry>();
        foreach (var track in project.Tracks)
        {
            if (!track.Enabled) continue;
            foreach (var clip in track.Clips.Where(c => c.Enabled))
            {
                token.ThrowIfCancellationRequested();
                var info = MediaProbe.Probe(clip.SourcePath, token: token);
                if (info == null || (!info.HasVideo && !info.HasAudio))
                    throw new InvalidDataException($"无法读取素材「{clip.Label}」，请检查文件是否损坏或已被替换。");
                entries.Add(new Entry(track, clip, index, info));
                inputs.Add("-i");
                inputs.Add(clip.SourcePath);
                index++;
            }
        }

        // ---------- 视频：每个片段单独定位，再逐层 overlay ----------
        var videoLabels = new List<string>();
        var videoIndex = 0;

        foreach (var entry in entries)
        {
            if (entry.Track.Kind != TrackKind.Video || !entry.Track.Enabled) continue;
            if (entry.Info == null || !entry.Info.HasVideo) continue;

            var clip = entry.Clip;
            var offsetTicks = (long)Math.Round(clip.TimelineStart * TimeBase);

            var parts = new List<string>
            {
                $"[{entry.Index}:v]trim=start={Num(clip.InPoint)}:end={Num(clip.OutPoint)}",
                $"setpts=(PTS-STARTPTS)/{Num(clip.Speed)}",
                $"fps={Num(outputFps)}",
                $"scale={outputWidth}:{outputHeight}:force_original_aspect_ratio=decrease:flags=bicubic",
                $"pad={outputWidth}:{outputHeight}:(ow-iw)/2:(oh-ih)/2:color={Color(project.BackgroundColor)}",
                "setsar=1",
                "format=yuv420p",
                $"settb=expr=1/{TimeBase}"
            };
            if (offsetTicks > 0) parts.Add($"setpts=PTS+{offsetTicks}");

            var label = $"cv{videoIndex++}";
            chainAppend(chains, parts, label);
            videoLabels.Add(label);
        }

        chains.Add($"[0:v]format=yuv420p,setsar=1[vbase]");

        var current = "vbase";
        var overlayIndex = 0;
        foreach (var label in videoLabels)
        {
            var next = $"vov{overlayIndex++}";
            chains.Add($"[{current}][{label}]overlay=x=0:y=0:eof_action=pass:format=auto[{next}]");
            current = next;
        }

        chains.Add($"[{current}]scale={outputWidth}:{outputHeight},setsar=1,format=yuv420p[{graph.VideoOut}]");

        // ---------- 音频：每个片段独立 adelay，再 amix ----------
        var audioLabels = new List<string>();
        if (includeAudio)
        {
            var audioIndex = 0;
            foreach (var entry in entries)
            {
                if (entry.Info == null || !entry.Info.HasAudio) continue;
                if (!entry.Track.Enabled || entry.Track.Muted) continue;

                var clip = entry.Clip;
                var volume = Math.Clamp(clip.Volume * entry.Track.Volume, 0, 4);
                if (volume <= 0.0001 || clip.SourceLength <= 0.01) continue;

                var parts = new List<string>
                {
                    $"[{entry.Index}:a]atrim=start={Num(clip.InPoint)}:end={Num(clip.OutPoint)}",
                    "asetpts=PTS-STARTPTS"
                };

                var tempo = BuildTempo(clip.Speed);
                if (!string.IsNullOrEmpty(tempo)) parts.Add(tempo);
                if (Math.Abs(volume - 1d) > 0.001) parts.Add($"volume={Num(volume)}");

                var fadeIn = clip.EffectiveFadeIn;
                var fadeOut = clip.EffectiveFadeOut;
                var dur = clip.Duration;
                if (fadeIn > 0.02) parts.Add($"afade=t=in:st=0:d={Num(fadeIn)}");
                if (fadeOut > 0.02) parts.Add($"afade=t=out:st={Num(Math.Max(0, dur - fadeOut))}:d={Num(fadeOut)}");

                parts.Add("aformat=sample_rates=48000:channel_layouts=stereo:sample_fmts=fltp");

                var delayMs = (long)Math.Max(0, Math.Round(clip.TimelineStart * 1000));
                if (delayMs > 0) parts.Add($"adelay={delayMs}:all=1");

                var label = $"ca{audioIndex++}";
                chainAppend(chains, parts, label);
                audioLabels.Add(label);
            }
        }

        if (audioLabels.Count == 1)
        {
            graph.AudioOut = $"{graph.VideoOut}_a";
            chains.Add($"[{audioLabels[0]}]anull[{graph.AudioOut}]");
            graph.HasAudio = true;
        }
        else if (audioLabels.Count > 1)
        {
            graph.AudioOut = $"{graph.VideoOut}_a";
            var joined = string.Concat(audioLabels.Select(l => $"[{l}]"));
            chains.Add($"{joined}amix=inputs={audioLabels.Count}:normalize=0:dropout_transition=0[{graph.AudioOut}]");
            graph.HasAudio = true;
        }

        graph.Text = string.Join(";\n", chains);
        return graph;
    }

    /// <summary>把 [input]filter1,filter2[label] 拼成一条合法的滤镜链。</summary>
    private static void chainAppend(List<string> chains, List<string> parts, string outputLabel)
    {
        var sb = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Count; i++) sb.Append(',').Append(parts[i]);
        sb.Append('[').Append(outputLabel).Append(']');
        chains.Add(sb.ToString());
    }

    /// <summary>atempo 单级只支持 0.5-2.0，超出范围时串联多级。</summary>
    private static string BuildTempo(double speed)
    {
        if (speed <= 0 || Math.Abs(speed - 1d) < 0.001) return "";
        var parts = new List<string>();
        var remaining = speed;
        while (remaining > 2.0)
        {
            parts.Add("atempo=2");
            remaining /= 2.0;
        }
        while (remaining < 0.5)
        {
            parts.Add("atempo=0.5");
            remaining /= 0.5;
        }
        if (Math.Abs(remaining - 1d) > 0.001) parts.Add($"atempo={Num(remaining)}");
        return string.Join(",", parts);
    }

    private sealed class Entry
    {
        public Entry(Track track, Clip clip, int index, MediaInfo? info)
        {
            Track = track; Clip = clip; Index = index; Info = info;
        }
        public Track Track { get; }
        public Clip Clip { get; }
        public int Index { get; }
        public MediaInfo? Info { get; }
    }
}

