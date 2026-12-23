using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LightCut.Core;

public static class ProjectIO
{
    public const string Extension = ".lcproj";

    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static string Serialize(Project project) => JsonSerializer.Serialize(project, Options);

    public static Project Deserialize(string json)
    {
        var project = JsonSerializer.Deserialize<Project>(json, Options)
                      ?? throw new InvalidDataException("项目文件内容为空或格式无法识别。");
        Normalize(project);
        return project;
    }

    public static void Save(Project project, string path)
    {
        var target = Path.GetFullPath(path);
        if (project.UsesSource(target)) throw new IOException("不能用工程文件覆盖源素材，请另选文件名。");
        var dir = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, $".lightcut-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, Serialize(project), System.Text.Encoding.UTF8);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    public static Project Load(string path) => Deserialize(File.ReadAllText(path, System.Text.Encoding.UTF8));

    /// <summary>修复外部编辑或旧版本带来的非法数据。</summary>
    public static void Normalize(Project project)
    {
        if (project.Tracks == null || project.Tracks.Any(t => t == null || t.Clips == null || t.Clips.Any(c => c == null)))
            throw new InvalidDataException("工程中的轨道或片段列表不完整。");
        if (!double.IsFinite(project.Fps)) project.Fps = 30;
        var ids = new HashSet<string>();
        string UniqueId(string id) => !string.IsNullOrWhiteSpace(id) && ids.Add(id) ? id : Guid.NewGuid().ToString("N");
        var color = project.BackgroundColor?.Trim().TrimStart('#');
        project.BackgroundColor = color?.Length == 6 && color.All(Uri.IsHexDigit) ? "#" + color : "#000000";
        project.Width = Math.Clamp(project.Width, 64, 7680);
        project.Height = Math.Clamp(project.Height, 64, 4320);
        if (project.Fps is < 1 or > 120) project.Fps = 30;
        if (string.IsNullOrWhiteSpace(project.Name)) project.Name = "未命名项目";

        foreach (var track in project.Tracks)
        {
            if (string.IsNullOrWhiteSpace(track.Name))
                track.Name = track.Kind == TrackKind.Video ? "视频轨" : "音频轨";
            track.Id = UniqueId(track.Id);
            track.Volume = double.IsFinite(track.Volume) ? Math.Clamp(track.Volume, 0, 2) : 1;

            foreach (var clip in track.Clips)
            {
                clip.Id = UniqueId(clip.Id);
                clip.SourcePath ??= "";
                if (!double.IsFinite(clip.SourceDuration) || !double.IsFinite(clip.InPoint) ||
                    !double.IsFinite(clip.OutPoint) || !double.IsFinite(clip.Speed) ||
                    !double.IsFinite(clip.TimelineStart) || !double.IsFinite(clip.Volume) ||
                    !double.IsFinite(clip.FadeIn) || !double.IsFinite(clip.FadeOut) ||
                    clip.TimelineStart > int.MaxValue || clip.SourceDuration > int.MaxValue || clip.OutPoint > int.MaxValue)
                    throw new InvalidDataException($"片段「{clip.Label}」的时间或属性数值无效。");
                if (clip.SourceDuration <= 0) clip.SourceDuration = Math.Max(clip.OutPoint, 0.1);
                clip.InPoint = Math.Clamp(clip.InPoint, 0, Math.Max(0, clip.SourceDuration - 0.04));
                clip.OutPoint = Math.Min(clip.SourceDuration, Math.Max(clip.InPoint + 0.04, clip.OutPoint));
                clip.Speed = Math.Clamp(clip.Speed, 0.25, 4.0);
                clip.TimelineStart = Math.Max(0, clip.TimelineStart);
                clip.Volume = Math.Clamp(clip.Volume, 0, 2);
                if (clip.FadeIn < 0) clip.FadeIn = 0;
                if (clip.FadeOut < 0) clip.FadeOut = 0;
            }
            track.SortClips();
        }

        if (project.Tracks.Count == 0) project.Tracks.Add(new Track { Kind = TrackKind.Video, Name = "视频轨 1" });
        if (!project.Tracks.Any(t => t.Kind == TrackKind.Video)) project.Tracks.Insert(0, new Track { Kind = TrackKind.Video, Name = "视频轨 1" });
        if (!project.Tracks.Any(t => t.Kind == TrackKind.Audio)) project.Tracks.Add(new Track { Kind = TrackKind.Audio, Name = "音频轨 1" });
    }
}

/// <summary>基于 JSON 快照的轻量撤销栈。</summary>
public sealed class UndoStack
{
    private readonly List<string> _undo = new();
    private readonly List<string> _redo = new();
    private readonly int _limit;

    public UndoStack(int limit = 40) => _limit = limit;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    /// <summary>在发生修改之前调用，记录当前状态。</summary>
    public void Record(string currentState)
    {
        if (_undo.Count > 0 && _undo[^1] == currentState) return;
        _undo.Add(currentState);
        if (_undo.Count > _limit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>返回上一个状态；没有可撤销内容时返回 null。</summary>
    public string? Undo(string currentState)
    {
        if (_undo.Count == 0) return null;
        var previous = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(currentState);
        if (_redo.Count > _limit) _redo.RemoveAt(0);
        return previous;
    }

    public string? Redo(string currentState)
    {
        if (_redo.Count == 0) return null;
        var next = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(currentState);
        return next;
    }
}

