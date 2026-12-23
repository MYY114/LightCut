using System.Drawing.Drawing2D;
using LightCut.Core;
using System.Windows.Forms.Integration;
using System.Windows.Controls;
using WF = System.Windows.Forms;

namespace LightCut.UI;

/// <summary>播放器主动发出的定位事件才回写时间线，避免定时器触发重复 seek。</summary>
public sealed class PreviewPanel : WF.UserControl
{
    private readonly ElementHost _host;
    private readonly MediaElement _player;
    private readonly WF.Timer _timer = new() { Interval = 50 };
    private readonly WF.Button _play = Theme.CreateButton("▶", true, 36);
    private readonly WF.Button _render = Theme.CreateButton("生成预览", false, 86);
    private readonly WF.Button _action = Theme.CreateButton("导入素材", true, 124);
    private readonly ScrubBar _scrub = new() { BackColor = Theme.Bg, AccessibleName = "播放位置" };
    private readonly WF.Label _time = TimeLabel(ContentAlignment.MiddleLeft);
    private readonly WF.Label _total = TimeLabel(ContentAlignment.MiddleRight);
    private readonly WF.Label _status = new()
    {
        Font = Theme.UiSmall, ForeColor = Theme.TextDim, AutoSize = false, AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft
    };

    private double _length, _position;
    private bool _playing, _busy, _hasItems, _edited;
    private string? _path;
    private Bitmap? _frame;
    private CancellationTokenSource? _frameJob;
    private Size _canvas;
    private Color _background;
    private bool _showCanvas;

    public event EventHandler<bool>? RenderRequested;
    public event EventHandler? ImportRequested;
    public event EventHandler<double>? PositionChanged;
    public event EventHandler? CancelRequested;

    public bool HasMedia => _path != null;
    public double MediaDuration { get; private set; }

    private static WF.Label TimeLabel(ContentAlignment align) => new()
    {
        Text = "00:00.00", Font = Theme.MonoSmall, ForeColor = Theme.Text, AutoSize = false, TextAlign = align
    };

    public PreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Bg;
        _player = new MediaElement
        {
            LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual,
            Stretch = System.Windows.Media.Stretch.Uniform, Volume = 0.8, ScrubbingEnabled = true
        };
        _player.MediaOpened += (_, _) =>
        {
            if (!HasMedia || IsDisposed) return;
            MediaDuration = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan.TotalSeconds : 0;
            if (_length <= 0) SetTimeline(MediaDuration, _position, false);
            Position = _position;
        };
        _player.MediaEnded += (_, _) =>
        {
            if (!HasMedia || IsDisposed) return;
            Pause();
            SeekFromPlayer(0);
        };
        _player.MediaFailed += (_, e) =>
        {
            if (!HasMedia || IsDisposed) return;
            ClearPreview("播放失败，请检查系统媒体组件：" + e.ErrorException?.Message, error: true);
        };
        _host = new ElementHost { Child = _player, BackColor = Color.Black, Visible = false };
        _play.Height = _render.Height = 28;
        _play.AccessibleName = "播放或暂停预览";
        _play.Click += (_, _) => TogglePlay();
        _render.Click += (_, _) =>
        {
            if (_busy) CancelRequested?.Invoke(this, EventArgs.Empty);
            else RenderRequested?.Invoke(this, false);
        };
        _action.Click += (_, _) =>
        {
            if (_length > 0) RenderRequested?.Invoke(this, true);
            else ImportRequested?.Invoke(this, EventArgs.Empty);
        };
        _scrub.ValuePreview += (_, v) => SeekFromPlayer(v);
        _timer.Tick += (_, _) =>
        {
            if (!HasMedia || _scrub.IsDragging || MediaDuration <= 0) return;
            ShowPosition(_player.Position.TotalSeconds);
            PositionChanged?.Invoke(this, _position);
        };
        Controls.AddRange([_host, _play, _render, _action, _scrub, _time, _total, _status]);
        SetTimeline(0, 0, false);
    }

    public void SetTimeline(double duration, double position, bool hasItems)
    {
        _length = duration;
        _hasItems = hasItems;
        _scrub.Maximum = Math.Max(0.01, duration);
        _scrub.Enabled = duration > 0;
        _total.Text = Theme.Timecode(duration);
        ShowPosition(position);
        UpdateActions();
    }

    private void UpdateActions()
    {
        _play.Enabled = !_busy && _length > 0;
        _render.Enabled = _busy || _length > 0;
        _render.Text = _busy ? "取消生成" : HasMedia ? "重新加载" : "生成预览";
        _action.Visible = !_showCanvas && !HasMedia && !_busy && (_length > 0 || !_hasItems);
        _action.Text = _length > 0 ? "生成并播放" : "导入素材";
        Invalidate();
    }

    private void ResetFrame()
    {
        _frameJob?.Cancel();
        _frameJob = null;
        _frame?.Dispose();
        _frame = null;
        _showCanvas = false;
    }

    // 定位只抽取最上层的当前帧。连续移动播放头时取消上一帧，避免积压解码任务。
    public async Task ShowFrameAsync(Project project)
    {
        if (HasMedia || _busy || !IsHandleCreated || IsDisposed) return;
        ResetFrame();
        if (project.IsEmpty || !project.VideoTracks.Any(t => t.Enabled && t.Clips.Any(c => c.Enabled)))
        {
            UpdateActions();
            return;
        }

        _canvas = new Size(project.Width, project.Height);
        _background = ColorTranslator.FromHtml(project.BackgroundColor);
        var time = _position < project.Duration ? _position : Math.Max(0, project.Duration - 1 / project.Fps);
        var clip = project.FirstClipAt(time);
        _showCanvas = true;
        UpdateActions();
        if (clip == null)
        {
            SetStatus("当前时间没有视频片段   ·   空格生成并播放预览");
            return;
        }

        var path = clip.SourcePath;
        var offset = clip.InPoint + (time - clip.TimelineStart) * clip.Speed;
        using var job = new CancellationTokenSource();
        _frameJob = job;
        SetStatus("正在定位…");
        try
        {
            await Task.Delay(100, job.Token);
            var image = await Task.Run(() => ThumbnailService.Capture(path, offset, preview: true, token: job.Token), job.Token);
            if (_frameJob != job || IsDisposed) { image?.Dispose(); return; }
            _frame = image;
            if (image == null)
            {
                _showCanvas = false;
                SetStatus("无法读取当前帧，请检查素材和 FFmpeg 设置", true);
            }
            else SetStatus("定位帧   ·   空格生成并播放预览");
            UpdateActions();
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_frameJob != job || IsDisposed) return;
            _showCanvas = false;
            SetStatus("定位失败：" + ex.Message, true);
            UpdateActions();
        }
        finally
        {
            if (_frameJob == job) _frameJob = null;
        }
    }

    public void SetBusy(bool busy)
    {
        if (busy) ResetFrame();
        _busy = busy;
        UpdateActions();
    }

    public void LoadPreview(string path, double startSeconds = 0, bool autoplay = false)
    {
        Pause();
        ResetFrame();
        _path = path;
        _edited = false;
        MediaDuration = 0;
        _position = Math.Max(0, startSeconds);
        _host.Visible = true;
        _player.Close();
        _player.Source = new Uri(System.IO.Path.GetFullPath(path));
        _player.Pause();
        if (autoplay) Play();
        SetStatus("代理预览   ·   空格播放 / 暂停");
        UpdateActions();
    }

    public void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.ForeColor = error ? Theme.Danger : Theme.TextDim;
    }

    public void ClearPreview(string? message = null, bool edited = false, bool error = false)
    {
        Pause();
        ResetFrame();
        _edited = edited;
        _path = null;
        MediaDuration = 0;
        _player.Close();
        _host.Visible = false;
        SetStatus(message ?? "", error);
        UpdateActions();
    }

    public void TogglePlay()
    {
        if (_busy) return;
        if (!HasMedia) RenderRequested?.Invoke(this, true);
        else if (_playing) Pause();
        else Play();
    }

    public void Play()
    {
        if (!HasMedia) return;
        if (_length > 0 && _position >= _length) Position = 0;
        _player.Play();
        _playing = true;
        _play.Text = "❚❚";
        _timer.Start();
    }

    public void Pause()
    {
        _timer.Stop();
        if (_playing) _player.Pause();
        _playing = false;
        _play.Text = "▶";
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Position
    {
        get => _position;
        set
        {
            ShowPosition(value);
            if (HasMedia && MediaDuration > 0)
                _player.Position = TimeSpan.FromSeconds(Math.Min(_position, MediaDuration));
        }
    }

    private void ShowPosition(double seconds)
    {
        _position = Math.Clamp(seconds, 0, _length);
        _time.Text = Theme.Timecode(_position);
        _scrub.Value = _position;
    }

    private void SeekFromPlayer(double seconds)
    {
        Position = seconds;
        PositionChanged?.Invoke(this, _position);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ResetFrame();
            _timer.Dispose();
            _path = null;
            _player.Close();
        }
        base.Dispose(disposing);
    }

    private Rectangle ScreenArea => new(10, 10, Math.Max(1, Width - 20), Math.Max(1, Height - 76));

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_host == null) return;
        _host.Bounds = ScreenArea;
        var y = Height - 36;
        _action.Location = new Point((Width - _action.Width) / 2, ScreenArea.Y + ScreenArea.Height / 2 + 32);
        _play.Location = new Point(10, y);
        _time.Bounds = new Rectangle(54, y, 84, 28);
        _render.Location = new Point(Width - 96, y);
        _total.Bounds = new Rectangle(_render.Left - 92, y, 84, 28);
        _scrub.Bounds = new Rectangle(_time.Right + 4, y + 5, Math.Max(8, _total.Left - _time.Right - 8), 18);
        _status.Bounds = new Rectangle(12, y - 24, Width - 24, 20);
    }

    private static Rectangle Fit(Size content, Rectangle area)
    {
        var ratio = Math.Min((double)area.Width / content.Width, (double)area.Height / content.Height);
        var width = Math.Max(1, (int)Math.Round(content.Width * ratio));
        var height = Math.Max(1, (int)Math.Round(content.Height * ratio));
        return new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }

    protected override void OnPaint(WF.PaintEventArgs e)
    {
        var g = e.Graphics;
        var area = ScreenArea;
        g.Clear(Theme.Bg);
        using var bg = new SolidBrush(Color.FromArgb(14, 16, 21));
        using var border = new Pen(Theme.Border);
        g.FillRectangle(bg, area);
        g.DrawRectangle(border, area);
        if (HasMedia) return;
        if (_showCanvas)
        {
            var canvas = Fit(_canvas, area);
            using var fill = new SolidBrush(_background);
            g.FillRectangle(fill, canvas);
            if (_frame != null) g.DrawImage(_frame, Fit(_frame.Size, canvas));
            return;
        }

        var cx = area.X + area.Width / 2;
        var cy = area.Y + area.Height / 2;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var frame = new Pen(Theme.Accent, 2);
        using var shape = Theme.RoundRect(new Rectangle(cx - 20, cy - 67, 40, 28), 6);
        g.DrawPath(frame, shape);
        using var blue = new SolidBrush(Theme.Accent);
        g.FillPolygon(blue, new Point[] { new(cx - 4, cy - 60), new(cx - 4, cy - 46), new(cx + 7, cy - 53) });

        var title = _busy ? "正在生成预览" : _length > 0 ? (_edited ? "剪辑已更新" : "时间线已就绪")
            : _hasItems ? "将素材添加到时间线" : "从一段素材开始";
        var hint = _busy ? "可以继续剪辑，修改时间线会取消本次生成" :
            _length > 0 ? "按空格生成并播放预览，导出时使用原始素材" :
            _hasItems ? "双击左侧素材，或把它拖到下方轨道" : "拖入本地视频或音频，也可以按 Ctrl + I 选择文件";
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, title, Theme.Title, new Rectangle(12, cy - 28, Width - 24, 26), Theme.Text, flags);
        TextRenderer.DrawText(g, hint, Theme.Ui, new Rectangle(12, cy, Width - 24, 24), Theme.TextDim, flags);
    }
}
