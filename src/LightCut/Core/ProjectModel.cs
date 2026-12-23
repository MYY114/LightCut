using System.IO;
using System.Text.Json.Serialization;

namespace LightCut.Core;

public enum TrackKind
{
    Video,
    Audio
}

/// <summary>
/// 时间线上的一段素材。所有时间值单位为秒。
/// </summary>
public sealed class Clip
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SourcePath { get; set; } = "";
    public string DisplayName { get; set; } = "";

    /// <summary>源文件总时长。</summary>
    public double SourceDuration { get; set; }

    /// <summary>源文件内的入点。</summary>
    public double InPoint { get; set; }

    /// <summary>源文件内的出点。</summary>
    public double OutPoint { get; set; }

    /// <summary>播放速率，0.25 - 4.0。</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>在轨道上的起始时间。</summary>
    public double TimelineStart { get; set; }

    /// <summary>音量倍数，0 - 2。</summary>
    public double Volume { get; set; } = 1.0;

    public double FadeIn { get; set; }
    public double FadeOut { get; set; }
    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public double SourceLength => Math.Max(0d, OutPoint - InPoint);

    /// <summary>时间线上的占用长度 = 裁剪长度 / 变速。</summary>
    [JsonIgnore]
    public double Duration => Speed <= 1e-6 ? 0d : Math.Max(0.04d, SourceLength / Speed);

    [JsonIgnore]
    public double TimelineEnd => TimelineStart + Duration;

    [JsonIgnore]
    public double EffectiveFadeIn => Math.Min(Math.Max(0d, FadeIn), Duration * 0.5d);

    [JsonIgnore]
    public double EffectiveFadeOut => Math.Min(Math.Max(0d, FadeOut), Duration * 0.5d);

    [JsonIgnore]
    public string Label
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DisplayName)) return DisplayName;
            var name = Path.GetFileName(SourcePath);
            return string.IsNullOrWhiteSpace(name) ? "片段" : name;
        }
    }

    // 让分割后的两段在存盘、重开时仍能保持原来的边界。
    public static double MinimumSourceLength(double speed) => 0.04 * Math.Max(1, speed);

    public bool CanSplitAt(double time)
    {
        var min = MinimumSourceLength(Speed);
        var left = (time - TimelineStart) * Speed;
        return Enabled && left >= min && SourceLength - left >= min;
    }

    public Clip Clone()
    {
        var c = (Clip)MemberwiseClone();
        c.Id = Guid.NewGuid().ToString("N");
        return c;
    }

    public bool Intersects(double start, double end)
        => TimelineStart < end - 1e-6 && TimelineEnd > start + 1e-6;
}

public sealed class Track
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public TrackKind Kind { get; set; } = TrackKind.Video;
    public string Name { get; set; } = "";
    public bool Muted { get; set; }
    public double Volume { get; set; } = 1.0;
    public bool Enabled { get; set; } = true;
    public List<Clip> Clips { get; set; } = new();

    [JsonIgnore]
    public double Duration => Clips.Where(c => c.Enabled).Select(c => c.TimelineEnd).DefaultIfEmpty(0d).Max();

    public void SortClips() => Clips.Sort((a, b) => a.TimelineStart.CompareTo(b.TimelineStart));

    public Clip? FindClip(string id) => Clips.FirstOrDefault(c => c.Id == id);

    /// <summary>返回与 [start,end) 相交的片段。</summary>
    public IEnumerable<Clip> Overlapping(double start, double end, string? ignoreId = null)
        => Clips.Where(c => c.Id != ignoreId && c.Intersects(start, end));

    /// <summary>为一个新片段寻找不冲突的起点（同轨不允许重叠）。</summary>
    public double FindFreeStart(double desired, double length, string? ignoreId = null)
    {
        var start = Math.Max(0d, desired);
        foreach (var clip in Clips.Where(c => c.Id != ignoreId).OrderBy(c => c.TimelineStart))
        {
            if (clip.TimelineStart >= start + length - 1e-6) break;
            if (clip.Intersects(start, start + length)) start = clip.TimelineEnd;
        }
        return start;
    }

    // 裁剪只改变被拖动的边，不能越过同轨邻居或时间线零点。
    public void TrimStart(Clip clip, double originalStart, double originalIn, double delta)
    {
        var previousEnd = Clips.Where(c => c != clip && c.TimelineStart < originalStart)
            .Select(c => c.TimelineEnd).DefaultIfEmpty(0).Max();
        var lower = Math.Max(-originalIn / clip.Speed, previousEnd - originalStart);
        var upper = (clip.OutPoint - Clip.MinimumSourceLength(clip.Speed) - originalIn) / clip.Speed;
        var shift = Math.Clamp(delta, Math.Min(0, lower), Math.Max(0, upper));
        clip.InPoint = Math.Max(0, originalIn + shift * clip.Speed);
        clip.TimelineStart = Math.Max(0, originalStart + shift);
    }

    public void TrimEnd(Clip clip, double originalOut, double delta)
    {
        var nextStart = Clips.Where(c => c != clip && c.TimelineStart >= clip.TimelineStart)
            .Select(c => c.TimelineStart).DefaultIfEmpty(double.PositiveInfinity).Min();
        var upper = Math.Min(clip.SourceDuration, clip.InPoint + (nextStart - clip.TimelineStart) * clip.Speed);
        var lower = clip.InPoint + Clip.MinimumSourceLength(clip.Speed);
        clip.OutPoint = Math.Clamp(originalOut + delta * clip.Speed, Math.Min(lower, originalOut), Math.Max(upper, originalOut));
    }

    public Track Clone()
    {
        var t = new Track { Id = Guid.NewGuid().ToString("N"), Kind = Kind, Name = Name, Muted = Muted, Volume = Volume, Enabled = Enabled };
        foreach (var c in Clips) t.Clips.Add(c.Clone());
        return t;
    }
}

public sealed class Project
{
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "未命名项目";
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public double Fps { get; set; } = 30;
    public string BackgroundColor { get; set; } = "#000000";
    public List<Track> Tracks { get; set; } = new();

    [JsonIgnore]
    public double Duration
    {
        get
        {
            double max = 0;
            foreach (var t in Tracks)
            {
                if (!t.Enabled) continue;
                var d = t.Duration;
                if (d > max) max = d;
            }
            return max;
        }
    }

    [JsonIgnore]
    public IEnumerable<Track> VideoTracks => Tracks.Where(t => t.Kind == TrackKind.Video);

    [JsonIgnore]
    public IEnumerable<Track> AudioTracks => Tracks.Where(t => t.Kind == TrackKind.Audio);

    [JsonIgnore]
    public bool IsEmpty => Duration <= 0;

    public IEnumerable<string> SourcePaths() => Tracks.SelectMany(t => t.Clips)
        .Select(c => c.SourcePath).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase);

    public bool UsesSource(string fullPath) => SourcePaths()
        .Any(p => string.Equals(Path.GetFullPath(p), fullPath, StringComparison.OrdinalIgnoreCase));

    public static Project CreateDefault()
    {
        var p = new Project();
        p.Tracks.Add(new Track { Kind = TrackKind.Video, Name = "视频轨 1" });
        p.Tracks.Add(new Track { Kind = TrackKind.Audio, Name = "音频轨 1" });
        return p;
    }

    public Track AddTrack(TrackKind kind)
    {
        var prefix = kind == TrackKind.Video ? "视频轨 " : "音频轨 ";
        var sameKind = 1;
        while (Tracks.Any(t => t.Name == prefix + sameKind)) sameKind++;
        var track = new Track
        {
            Kind = kind,
            Name = prefix + sameKind
        };
        Tracks.Add(track);
        return track;
    }

    public void RemoveTrack(Track track)
    {
        if (Tracks.Count(t => t.Kind == track.Kind) <= 1) return; // 至少保留一条
        Tracks.Remove(track);
    }

    public (Track Track, Clip Clip)? Locate(string clipId)
    {
        foreach (var t in Tracks)
        {
            var c = t.FindClip(clipId);
            if (c != null) return (t, c);
        }
        return null;
    }

    public Clip? FirstClipAt(double time)
    {
        // 优先视频轨
        foreach (var t in VideoTracks.Reverse().Where(t => t.Enabled))
            foreach (var c in t.Clips)
                if (c.Enabled && time >= c.TimelineStart && time < c.TimelineEnd) return c;
        return null;
    }

    /// <summary>深拷贝（用于撤销快照）。</summary>
    public Project Clone()
    {
        var p = new Project
        {
            Version = Version, Name = Name, Width = Width, Height = Height,
            Fps = Fps, BackgroundColor = BackgroundColor
        };
        foreach (var t in Tracks) p.Tracks.Add(t.Clone());
        return p;
    }

    public static Project Empty() => new();
}

